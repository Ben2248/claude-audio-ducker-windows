using System.Runtime.InteropServices;

namespace ClaudeAudioDucker;

// Windows calls these on its own threads. Callbacks must not block, unregister or release COM objects,
// so they only record what cannot be queried later and wake the audio thread.
internal sealed class DeviceNotifications(Action changed) : IDeviceNotifications
{
    public void OnDeviceStateChanged(string deviceId, uint state) => changed();
    public void OnDeviceAdded(string deviceId) => changed();
    public void OnDeviceRemoved(string deviceId) => changed();

    // Every active device is watched, so neither the default device nor device properties matter.
    public void OnDefaultDeviceChanged(AudioFlow flow, int role, string? deviceId) { }
    public void OnPropertyValueChanged(string deviceId, PropertyKey key) { }
}

internal sealed class SessionCreatedNotifications(Action<IBaseSessionControl> created) : ISessionCreatedNotifications
{
    public void OnSessionCreated(IBaseSessionControl session) => created(session);
}

internal sealed class SessionNotifications(Action changed, Action<DisconnectReason> disconnected,
    Guid ownEventContext) : ISessionNotifications
{
    public void OnStateChanged(SessionState state) => changed();
    public void OnSessionDisconnected(DisconnectReason reason) => disconnected(reason);

    public void OnSimpleVolumeChanged(float volume, int mute, IntPtr eventContext)
    {
        // Our own fade steps must not wake the audio thread again.
        if (eventContext == IntPtr.Zero || Marshal.PtrToStructure<Guid>(eventContext) != ownEventContext)
            changed();
    }

    public void OnDisplayNameChanged(string? name, IntPtr eventContext) { }
    public void OnIconPathChanged(string? path, IntPtr eventContext) { }
    public void OnChannelVolumeChanged(uint channelCount, IntPtr volumes, uint changedChannel, IntPtr eventContext) { }
    public void OnGroupingParamChanged(IntPtr groupingParam, IntPtr eventContext) { }
}
