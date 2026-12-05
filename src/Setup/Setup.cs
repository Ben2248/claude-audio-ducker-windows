using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Setup
{
    internal const string Product = "Claude Audio Ducker";
    private const string AppFile = "ClaudeAudioDucker.exe";
    private const string RuntimeFeed = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json";

    [STAThread]
    private static int Main(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        bool launch = !args.Contains("--no-launch");
        bool uninstall = args.Contains("--uninstall");
        if (args.Any(arg => arg != "--quiet" && arg != "--no-launch" && arg != "--uninstall"))
            return 2;

        try
        {
            bool removeSelf = false;
            using (var mutex = new Mutex(false, @"Local\ClaudeAudioDucker.Setup"))
            {
                if (!mutex.WaitOne(0))
                    throw new InvalidOperationException("Claude Audio Ducker Setup is already running.");

                try
                {
                    if (uninstall)
                        removeSelf = Uninstall(InstallDirectory(), quiet);
                    else if (quiet)
                        Install(InstallDirectory(), GetArchitecture(), launch, null);
                    else
                        RunWithProgress(launch);
                }
                finally { mutex.ReleaseMutex(); }
            }
            if (removeSelf)
                WindowsIntegration.RemoveRunningUninstaller(InstallDirectory());
            return 0;
        }
        catch (Exception error)
        {
            if (quiet)
                Console.Error.WriteLine(error.Message);
            else
                MessageBox.Show(error.Message, Product + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void RunWithProgress(bool launch)
    {
        Application.EnableVisualStyles();
        using (var window = new Form())
        {
            window.Text = Product + " Setup";
            window.StartPosition = FormStartPosition.CenterScreen;
            window.FormBorderStyle = FormBorderStyle.FixedDialog;
            window.ControlBox = false;
            window.ClientSize = new System.Drawing.Size(440, 84);
            var label = new Label { Dock = DockStyle.Fill, Padding = new Padding(12), Text = "Preparing setup ..." };
            var progress = new ProgressBar { Dock = DockStyle.Bottom, Style = ProgressBarStyle.Marquee };
            window.Controls.Add(label);
            window.Controls.Add(progress);
            Exception failure = null;
            window.Shown += async (sender, args) =>
            {
                try
                {
                    IProgress<string> status = new Progress<string>(message => label.Text = message);
                    await Task.Run(() => Install(InstallDirectory(), GetArchitecture(), launch, status));
                }
                catch (Exception error) { failure = error; }
                finally { window.Close(); }
            };
            window.ShowDialog();
            if (failure != null)
                throw failure;
        }
    }

    private static bool Uninstall(string directory, bool quiet)
    {
        if (!quiet && MessageBox.Show("Remove " + Product + " and its settings?", Product + " Setup",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;

        bool removeSelf = WindowsIntegration.Unregister(directory, Path.Combine(directory, AppFile));
        if (!quiet)
            MessageBox.Show(Product + " was removed.", Product + " Setup", MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        return removeSelf;
    }

    private static string InstallDirectory()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "ClaudeAudioDucker");
    }

    internal static void Install(string directory, string architecture, bool launch, IProgress<string> status)
    {
        Report(status, "Checking the .NET Desktop Runtime ...");
        if (!HasDesktopRuntime(architecture))
        {
            Report(status, "Downloading the Microsoft .NET 10 Desktop Runtime ...");
            InstallDesktopRuntime(architecture, status);
        }

        Report(status, "Installing Claude Audio Ducker ...");
        Directory.CreateDirectory(directory);
        string destination = Path.Combine(directory, AppFile);
        string staging = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("app." + architecture))
            using (var output = File.Create(staging))
            {
                if (payload == null)
                    throw new InvalidOperationException("This setup package is missing the " + architecture + " build.");
                payload.CopyTo(output);
            }

            try
            {
                if (!File.Exists(destination))
                    File.Move(staging, destination);
                else if (HashFile(destination, SHA256.Create()) != HashFile(staging, SHA256.Create()))
                    File.Replace(staging, destination, null);
            }
            catch (IOException error)
            {
                throw new IOException("Could not update the installed app. Exit Claude Audio Ducker from the system tray and run setup again.", error);
            }
        }
        finally { File.Delete(staging); }

        WindowsIntegration.Register(directory, destination);

        if (launch)
            Process.Start(new ProcessStartInfo(destination) { UseShellExecute = true, WorkingDirectory = directory });
    }

    private static void InstallDesktopRuntime(string architecture, IProgress<string> status)
    {
        string installer = Path.Combine(Path.GetTempPath(), "dotnet-desktop-" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            DownloadRuntimeInstaller(architecture, installer);
            Report(status, "Installing the .NET Desktop Runtime. Windows may ask for administrator approval.");
            var launch = new ProcessStartInfo(installer, "/install /quiet /norestart")
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            int code;
            try
            {
                using (var process = Process.Start(launch))
                {
                    process.WaitForExit();
                    code = process.ExitCode;
                }
            }
            catch (Win32Exception error)
            {
                if (error.NativeErrorCode == 1223)
                    throw new InvalidOperationException("The .NET Desktop Runtime installation was cancelled.", error);
                throw;
            }
            if (code == 3010 && !HasDesktopRuntime(architecture))
                throw new InvalidOperationException("Restart Windows to finish installing the .NET Desktop Runtime, then run setup again.");
            if ((code != 0 && code != 3010) || !HasDesktopRuntime(architecture))
                throw new InvalidOperationException("The Microsoft .NET Desktop Runtime installer did not complete successfully. Exit code: " + code);
        }
        finally { File.Delete(installer); }
    }

    internal static void DownloadRuntimeInstaller(string architecture, string destination)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        using (var client = new WebClient())
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            var feed = serializer.Deserialize<Dictionary<string, object>>(client.DownloadString(RuntimeFeed));
            string version = (string)feed["latest-runtime"];
            string rid = "win-" + architecture;
            string name = "windowsdesktop-runtime-" + rid + ".exe";
            var release = Objects(feed["releases"]).First(item => (string)item["release-version"] == version);
            var desktop = (Dictionary<string, object>)release["windowsdesktop"];
            var file = Objects(desktop["files"]).First(item => (string)item["rid"] == rid && (string)item["name"] == name);
            var address = new Uri((string)file["url"]);
            if (address.Scheme != Uri.UriSchemeHttps || address.Host != "builds.dotnet.microsoft.com")
                throw new InvalidDataException("Microsoft's runtime download URL was not recognized.");

            client.DownloadFile(address, destination);
            string expected = (string)file["hash"];
            if (!string.Equals(HashFile(destination, SHA512.Create()), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded Microsoft installer failed SHA-512 verification.");
        }
    }

    private static IEnumerable<Dictionary<string, object>> Objects(object value)
    {
        return ((System.Collections.IEnumerable)value).Cast<Dictionary<string, object>>();
    }

    internal static bool HasDesktopRuntime(string architecture)
    {
        string location;
        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var entry = machine.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\" + architecture))
            location = entry == null ? null : entry.GetValue("InstallLocation") as string;

        string programFiles = Environment.GetEnvironmentVariable("ProgramW6432") ??
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return ValidRuntime(location) || ValidRuntime(Path.Combine(programFiles, "dotnet"));
    }

    private static bool ValidRuntime(string location)
    {
        if (string.IsNullOrEmpty(location) || !File.Exists(Path.Combine(location, "dotnet.exe")))
            return false;

        var desktop = Path.Combine(location, "shared", "Microsoft.WindowsDesktop.App");
        var core = Path.Combine(location, "shared", "Microsoft.NETCore.App");
        return HasRelease(desktop, "System.Windows.Forms.dll") && HasRelease(core, "coreclr.dll");
    }

    private static bool HasRelease(string directory, string library)
    {
        return Directory.Exists(directory) && Directory.EnumerateDirectories(directory).Any(path =>
        {
            Version version;
            return Version.TryParse(Path.GetFileName(path), out version) && version.Major == 10 &&
                version.Minor == 0 && File.Exists(Path.Combine(path, library));
        });
    }

    private static string HashFile(string path, HashAlgorithm algorithm)
    {
        using (algorithm)
        using (var file = File.OpenRead(path))
            return BitConverter.ToString(algorithm.ComputeHash(file)).Replace("-", "");
    }

    private static void Report(IProgress<string> progress, string message)
    {
        if (progress != null)
            progress.Report(message);
    }

    internal static string GetArchitecture()
    {
        ushort process, native;
        try
        {
            if (IsWow64Process2(Process.GetCurrentProcess().Handle, out process, out native))
            {
                if (native == 0x8664)
                    return "x64";
                if (native == 0xAA64)
                    return "arm64";
                throw new PlatformNotSupportedException("This release requires 64-bit Windows on x64 or ARM64.");
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Early Windows 10 releases do not export IsWow64Process2.
            if (Environment.Is64BitOperatingSystem)
                return "x64";
        }
        throw new PlatformNotSupportedException("This release requires 64-bit Windows on x64 or ARM64.");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsWow64Process2(IntPtr processHandle, out ushort processMachine, out ushort nativeMachine);
}
