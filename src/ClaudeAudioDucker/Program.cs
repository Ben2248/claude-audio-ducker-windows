namespace ClaudeAudioDucker;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var singleInstance = new Mutex(true, @"Local\ClaudeAudioDucker.7B55E51A", out bool firstInstance);
        if (!firstInstance)
            return;

        ApplicationConfiguration.Initialize();
        using var tray = new TrayApp();
        Application.Run(tray);
    }
}
