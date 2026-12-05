using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

// The Start menu entry, the entry under installed apps in Windows Settings, and their removal.
internal static class WindowsIntegration
{
    private const string UninstallerFile = "Uninstall.exe";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ClaudeAudioDucker";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "ClaudeAudioDucker";

    private static string Shortcut
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Setup.Product + ".lnk"); }
    }

    internal static void Register(string directory, string application)
    {
        Assembly setup = Assembly.GetExecutingAssembly();
        string uninstaller = Path.Combine(directory, UninstallerFile);
        if (!SamePath(setup.Location, uninstaller))
            File.Copy(setup.Location, uninstaller, true);

        CreateShortcut(application, directory);

        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", Setup.Product);
            key.SetValue("DisplayVersion", setup.GetName().Version.ToString(3));
            key.SetValue("Publisher", "UnsanitizedUser");
            key.SetValue("DisplayIcon", application);
            key.SetValue("InstallLocation", directory);
            key.SetValue("UninstallString", "\"" + uninstaller + "\" --uninstall");
            key.SetValue("QuietUninstallString", "\"" + uninstaller + "\" --uninstall --quiet");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    // Returns true if the running uninstaller is still in place and RemoveRunningUninstaller must follow.
    internal static bool Unregister(string directory, string application)
    {
        // Deleting the app first leaves everything else untouched while it is still running.
        try { File.Delete(application); }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException))
                throw;
            throw new IOException("Could not remove the app. Exit Claude Audio Ducker from the system tray and try again.", error);
        }

        File.Delete(Shortcut);

        using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
        {
            // Leave a startup entry alone if it points to a copy somewhere else.
            if (key != null && string.Equals(key.GetValue(RunValue) as string, "\"" + application + "\"",
                    StringComparison.OrdinalIgnoreCase))
                key.DeleteValue(RunValue, false);
        }

        string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ClaudeAudioDucker");
        if (Directory.Exists(settings))
        {
            File.Delete(Path.Combine(settings, "settings.json"));
            File.Delete(Path.Combine(settings, "settings.json.tmp"));
            DeleteIfEmpty(settings);
        }

        Registry.CurrentUser.DeleteSubKey(UninstallKey, false);

        string uninstaller = Path.Combine(directory, UninstallerFile);
        if (SamePath(Assembly.GetExecutingAssembly().Location, uninstaller))
            return true;

        File.Delete(uninstaller);
        DeleteIfEmpty(directory);
        return false;
    }

    // A running program cannot delete itself, so a delayed command does it after this process has exited.
    internal static void RemoveRunningUninstaller(string directory)
    {
        string folder = Path.GetFileName(directory);
        string command = @"/d /c %SystemRoot%\System32\ping.exe -n 4 127.0.0.1 >nul & del /f /q " +
            folder + @"\" + UninstallerFile + " & rmdir " + folder;
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), command)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(directory)
        });
    }

    private static void CreateShortcut(string target, string workingDirectory)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell", true);
        object shell = Activator.CreateInstance(shellType);
        object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
            new object[] { Shortcut });
        Type linkType = link.GetType();
        linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target });
        linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { workingDirectory });
        linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
    }

    private static void DeleteIfEmpty(string directory)
    {
        if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
            Directory.Delete(directory);
    }

    private static bool SamePath(string first, string second)
    {
        return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
    }
}
