using System.Security;

namespace ClaudeAudioDucker;

internal sealed class TrayApp : ApplicationContext
{
    private readonly AudioMonitor monitor;
    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon tray;
    private readonly SessionWindow sessionWindow;
    private Options options = Preferences.Load();
    private bool disposed;

    public TrayApp()
    {
        var status = new ToolStripMenuItem { Enabled = false };
        var active = new ToolStripMenuItem("Automatic volume reduction");
        var settings = new ToolStripMenuItem("Settings ...");
        var startup = new ToolStripMenuItem("Start with Windows");
        var exit = new ToolStripMenuItem("Exit");

        monitor = new AudioMonitor(options);
        active.Click += (_, _) => Save(options with { Enabled = !options.Enabled });
        settings.Click += (_, _) => OpenSettings();
        startup.Click += (_, _) => ChangeStartup();
        exit.Click += (_, _) => ExitThread();
        menu.Opening += (_, _) =>
        {
            status.Text = monitor.Status;
            active.Checked = options.Enabled;
            startup.Checked = ReadStartup();
        };
        menu.Items.AddRange([status, new ToolStripSeparator(), active, settings, startup,
            new ToolStripSeparator(), exit]);

        tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Claude Audio Ducker",
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => OpenSettings();

        sessionWindow = new SessionWindow(ExitThread);
    }

    private static bool ReadStartup()
    {
        try { return Preferences.StartsWithWindows(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    private static void ChangeStartup()
    {
        try { Preferences.SetStartWithWindows(!Preferences.StartsWithWindows()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            ShowError("Could not change the Windows startup setting.", error);
        }
    }

    private void OpenSettings()
    {
        using var dialog = new SettingsDialog(options);
        if (dialog.ShowDialog() == DialogResult.OK)
            Save(dialog.Selection);
    }

    private void Save(Options selection)
    {
        try
        {
            Preferences.Save(selection);
            options = selection;
            monitor.Configure(selection);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not save your settings.", error);
        }
    }

    private static void ShowError(string message, Exception error) =>
        MessageBox.Show($"{message}{Environment.NewLine}{error.Message}", "Claude Audio Ducker",
            MessageBoxButtons.OK, MessageBoxIcon.Error);

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            monitor.Dispose();
            sessionWindow.DestroyHandle();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class SessionWindow : NativeWindow
    {
        private readonly Action endSession;

        public SessionWindow(Action endSession)
        {
            this.endSession = endSession;
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message message)
        {
            const int wmEndSession = 0x0016;
            if (message.Msg == wmEndSession && message.WParam != 0)
                endSession();

            base.WndProc(ref message);
        }
    }
}
