using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ClaudeAudioDucker;

// Watches every active audio device and its sessions. All members belong to the audio thread.
// "changed" is invoked on Windows' threads whenever Synchronize may find something new.
internal sealed class CoreAudio : IDisposable
{
    private const uint ActiveDevices = 1;
    private static readonly Guid DeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    private readonly IDeviceEnumerator enumerator = (IDeviceEnumerator)Activator.CreateInstance(
        Type.GetTypeFromCLSID(DeviceEnumeratorClass, throwOnError: true)!)!;
    private readonly Dictionary<string, AudioDevice> devices = [];
    private readonly List<AudioDevice> closing = [];
    private readonly DeviceNotifications notifications;
    private readonly Action changed;
    private bool listening;
    private volatile bool serviceStopped;

    public CoreAudio(Action changed)
    {
        this.changed = changed;
        notifications = new DeviceNotifications(changed);
    }

    // Nothing registered with a stopped audio service survives, so the owner has to start over.
    public bool ServiceStopped => serviceStopped;

    public bool HasDevices => devices.Count > 0;

    public IEnumerable<AudioSession> Sessions(AudioFlow flow) =>
        devices.Values.Where(device => device.Flow == flow).SelectMany(device => device.Sessions);

    // Returns false if something could not be read or registered and should be tried again.
    public bool Synchronize()
    {
        listening = listening || enumerator.RegisterEndpointNotificationCallback(notifications) >= 0;
        bool complete = listening;
        complete &= SynchronizeDevices(AudioFlow.Capture);
        complete &= SynchronizeDevices(AudioFlow.Render);
        foreach (var device in devices.Values)
            complete &= device.Synchronize();

        return complete;
    }

    // Call once the caller no longer uses any lost session.
    public void ReleaseRetired()
    {
        foreach (var device in closing)
            device.Dispose();

        closing.Clear();
        foreach (var device in devices.Values)
            device.ReleaseRetired();
    }

    private bool SynchronizeDevices(AudioFlow flow)
    {
        if (enumerator.EnumAudioEndpoints(flow, ActiveDevices, out var collection) < 0)
            return false;

        try
        {
            if (collection.GetCount(out uint count) < 0)
                return false;

            var present = new HashSet<string>();
            bool listed = true;
            bool opened = true;
            for (uint index = 0; index < count; index++)
            {
                if (collection.Item(index, out var endpoint) < 0)
                {
                    listed = false;
                    continue;
                }

                try
                {
                    if (endpoint.GetId(out string id) < 0)
                    {
                        listed = false;
                        continue;
                    }

                    present.Add(id);
                    if (devices.TryGetValue(id, out var known))
                    {
                        if (!known.Disconnected)
                            continue;

                        Close(id, known);
                    }

                    if (AudioDevice.TryOpen(endpoint, flow, changed, () => serviceStopped = true) is { } device)
                        devices.Add(id, device);
                    else
                        opened = false;
                }
                finally { Release(endpoint); }
            }

            // An incomplete list cannot tell which devices are gone.
            if (listed)
            {
                foreach (var (id, device) in devices)
                {
                    if (device.Flow == flow && !present.Contains(id))
                        Close(id, device);
                }
            }

            return listed && opened;
        }
        finally { Release(collection); }
    }

    private void Close(string id, AudioDevice device)
    {
        devices.Remove(id);
        device.MarkLost();
        closing.Add(device);
    }

    public void Dispose()
    {
        if (listening)
            enumerator.UnregisterEndpointNotificationCallback(notifications);

        foreach (var device in devices.Values.Concat(closing))
            device.Dispose();

        Release(enumerator);
    }

    internal static void Release(object value) => Marshal.ReleaseComObject(value);
}

internal sealed class AudioDevice : IDisposable
{
    private static readonly Guid SessionManagerId = typeof(ISessionManager).GUID;

    private readonly ISessionManager manager;
    private readonly SessionCreatedNotifications notifications;
    private readonly ConcurrentQueue<IBaseSessionControl> created = new();
    private readonly Dictionary<string, AudioSession> sessions = [];
    private readonly Action changed;
    private readonly Action serviceStopped;
    private volatile bool disconnected;

    private AudioDevice(ISessionManager manager, AudioFlow flow, Action changed, Action serviceStopped)
    {
        this.manager = manager;
        this.changed = changed;
        this.serviceStopped = serviceStopped;
        Flow = flow;
        // The session enumerator may not know new sessions yet, so keep the ones Windows hands over.
        notifications = new SessionCreatedNotifications(session =>
        {
            created.Enqueue(session);
            changed();
        });
    }

    public AudioFlow Flow { get; }

    // Windows disconnected a session. The device then has to be opened again.
    public bool Disconnected => disconnected;

    public IEnumerable<AudioSession> Sessions => sessions.Values.Where(session => !session.IsLost);

    public static AudioDevice? TryOpen(IAudioDevice endpoint, AudioFlow flow, Action changed, Action serviceStopped)
    {
        if (endpoint.Activate(SessionManagerId, 23, IntPtr.Zero, out var instance) < 0)
            return null;

        var device = new AudioDevice((ISessionManager)instance, flow, changed, serviceStopped);
        if (device.manager.RegisterSessionNotification(device.notifications) >= 0)
            return device;

        CoreAudio.Release(instance);
        return null;
    }

    // Windows only starts reporting new sessions after they have been enumerated once.
    public bool Synchronize()
    {
        bool complete = true;
        while (created.TryDequeue(out var session))
            complete &= Add(session);

        if (manager.GetSessionEnumerator(out var enumerator) < 0)
            return false;

        try
        {
            if (enumerator.GetCount(out int count) < 0)
                return false;

            for (int index = 0; index < count; index++)
                complete &= enumerator.GetSession(index, out var session) >= 0 && Add(session);

            return complete;
        }
        finally { CoreAudio.Release(enumerator); }
    }

    // Takes ownership of the reference.
    private bool Add(IBaseSessionControl reference)
    {
        bool retained = false;
        try
        {
            var control = (ISessionControl)reference;
            if (control.GetState(out var state) < 0 || control.GetSessionInstanceIdentifier(out string id) < 0)
                return false;

            if (state == SessionState.Expired)
                return true;

            if (sessions.TryGetValue(id, out var known))
            {
                if (!known.HasExpired)
                    return true;

                // Replace the expired session once its volume has been restored.
                if (known.InUse)
                    return false;

                sessions.Remove(id);
                known.Dispose();
            }

            if (AudioSession.TryWatch(reference, id, changed, OnDisconnected) is not { } session)
                return false;

            sessions.Add(id, session);
            retained = true;
            return true;
        }
        finally
        {
            if (!retained)
                CoreAudio.Release(reference);
        }
    }

    private void OnDisconnected(DisconnectReason reason)
    {
        disconnected = true;
        if (reason == DisconnectReason.ServerShutdown)
            serviceStopped();
    }

    public void MarkLost()
    {
        foreach (var session in sessions.Values)
            session.MarkLost();
    }

    public void ReleaseRetired()
    {
        foreach (var (id, session) in sessions)
        {
            if (!session.InUse && (session.IsLost || session.HasExpired))
            {
                sessions.Remove(id);
                session.Dispose();
            }
        }
    }

    public void Dispose()
    {
        manager.UnregisterSessionNotification(notifications);
        while (created.TryDequeue(out var session))
            CoreAudio.Release(session);

        foreach (var session in sessions.Values)
            session.Dispose();

        sessions.Clear();
        CoreAudio.Release(manager);
    }
}

internal sealed class AudioSession : IDisposable
{
    // Marks our own volume changes.
    public static readonly Guid VolumeEventContext = new("2DF7F0F6-0564-4254-954A-AC3995B539C6");
    private const float SilencePeak = 0.0001f; // -80 dB

    private readonly IBaseSessionControl reference;
    private readonly ISessionControl control;
    private readonly SessionNotifications notifications;
    private volatile bool lost;

    private AudioSession(IBaseSessionControl reference, string id, Action changed,
        Action<DisconnectReason> disconnected)
    {
        this.reference = reference;
        control = (ISessionControl)reference;
        Id = id;
        notifications = new SessionNotifications(changed, reason =>
        {
            lost = true;
            disconnected(reason);
            changed();
        }, VolumeEventContext);
    }

    public string Id { get; }

    // Set while the caller holds on to the session, which postpones its release.
    public bool InUse { get; set; }

    // The session was disconnected or its device is gone.
    public bool IsLost => lost;

    public bool HasExpired => TryGetState(out var state) && state == SessionState.Expired;

    public static AudioSession? TryWatch(IBaseSessionControl reference, string id, Action changed,
        Action<DisconnectReason> disconnected)
    {
        var session = new AudioSession(reference, id, changed, disconnected);
        return session.control.RegisterAudioSessionNotification(session.notifications) >= 0 ? session : null;
    }

    public bool TryGetState(out SessionState state) => control.GetState(out state) >= 0;
    public int GetProcessId(out uint processId) => control.GetProcessId(out processId);
    public bool IsSystemSounds => control.IsSystemSoundsSession() == 0;
    public ISessionVolume? Volume => reference as ISessionVolume;

    // An active stream may carry nothing but silence. Only the level tells, and Windows has no event for it.
    public bool IsAudible => reference is ISessionMeter meter && meter.GetPeakValue(out float peak) >= 0 &&
        peak > SilencePeak;

    public void MarkLost() => lost = true;

    public void Dispose()
    {
        control.UnregisterAudioSessionNotification(notifications);
        CoreAudio.Release(reference);
    }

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
