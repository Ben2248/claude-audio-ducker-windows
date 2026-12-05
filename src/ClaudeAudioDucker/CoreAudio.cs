using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ClaudeAudioDucker;

internal sealed class CoreAudio : IDisposable
{
    private static readonly Guid DeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid SessionManagerId = typeof(ISessionManager).GUID;
    private readonly IDeviceEnumerator devices = (IDeviceEnumerator)Activator.CreateInstance(
        Type.GetTypeFromCLSID(DeviceEnumeratorClass, throwOnError: true)!)!;

    // Return true from visit to retain the session on the audio thread.
    public bool Scan(AudioFlow flow, Func<AudioSession, bool> visit)
    {
        if (devices.EnumAudioEndpoints(flow, 1, out var collection) < 0)
            return false;

        try
        {
            if (collection.GetCount(out uint count) < 0)
                return false;

            bool complete = true;
            for (uint index = 0; index < count; index++)
            {
                if (collection.Item(index, out var device) < 0)
                {
                    complete = false;
                    continue;
                }

                try { complete &= ScanDevice(device, visit); }
                finally { Release(device); }
            }

            return complete;
        }
        finally { Release(collection); }
    }

    private static bool ScanDevice(IAudioDevice device, Func<AudioSession, bool> visit)
    {
        if (device.Activate(SessionManagerId, 23, IntPtr.Zero, out var manager) < 0)
            return false;

        try
        {
            if (((ISessionManager)manager).GetSessionEnumerator(out var sessions) < 0)
                return false;

            try
            {
                if (sessions.GetCount(out int count) < 0)
                    return false;

                for (int index = 0; index < count; index++)
                {
                    if (sessions.GetSession(index, out var control) < 0)
                        continue;

                    bool retained = false;
                    try { retained = visit(new AudioSession(control)); }
                    finally
                    {
                        if (!retained)
                            Release(control);
                    }
                }

                return true;
            }
            finally { Release(sessions); }
        }
        finally { Release(manager); }
    }

    public void Dispose() => Release(devices);

    internal static void Release(object value) => Marshal.ReleaseComObject(value);
}

internal sealed class AudioSession(IBaseSessionControl reference) : IDisposable
{
    private readonly ISessionControl control = (ISessionControl)reference;

    public bool TryGetState(out SessionState state) => control.GetState(out state) >= 0;
    public bool TryGetId(out string id) => control.GetSessionInstanceIdentifier(out id) >= 0;
    public int GetProcessId(out uint processId) => control.GetProcessId(out processId);
    public bool IsSystemSounds => control.IsSystemSoundsSession() == 0;
    public ISessionVolume? Volume => reference as ISessionVolume;

    public void Dispose() => CoreAudio.Release(reference);

    public static bool? IsClaude(uint processId)
    {
        if (processId == 0)
            return null;

        try
        {
            using var process = Process.GetProcessById((int)processId);
            // The desktop executable also hosts the Electron audio subprocess.
            return string.Equals(process.ProcessName, "Claude", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }
}
