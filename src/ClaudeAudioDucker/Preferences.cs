using System.Text.Json;
using Microsoft.Win32;

namespace ClaudeAudioDucker;

internal static class Preferences
{
    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ClaudeAudioDucker", "settings.json");

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "ClaudeAudioDucker";
    private static string LaunchCommand => $"\"{Application.ExecutablePath}\"";

    public static Options Load()
    {
        try
        {
            var options = JsonSerializer.Deserialize<Options>(File.ReadAllText(SettingsFile));
            return options is null ? new() : options with
            {
                Reduction = Math.Clamp(options.Reduction, 0, 100),
                MaximumVolume = Math.Clamp(options.MaximumVolume, 0, 100),
                FadeMilliseconds = Math.Clamp(options.FadeMilliseconds, 100, 2000)
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public static void Save(Options options)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        string temporary = SettingsFile + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(options));
        File.Move(temporary, SettingsFile, overwrite: true);
    }

    public static bool StartsWithWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return string.Equals(key?.GetValue(RunValue) as string, LaunchCommand, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(RunValue, LaunchCommand, RegistryValueKind.String);
        else
            key.DeleteValue(RunValue, throwOnMissingValue: false);
    }
}
