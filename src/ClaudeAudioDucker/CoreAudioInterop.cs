using System.Runtime.InteropServices;

namespace ClaudeAudioDucker;

internal enum AudioFlow { Render, Capture }
internal enum SessionState { Inactive, Active, Expired }

internal enum DisconnectReason
{
    DeviceRemoval,
    ServerShutdown,
    FormatChanged,
    SessionLogoff,
    SessionDisconnected,
    ExclusiveModeOverride
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid Format;
    public uint Id;
}

// The unused slots preserve the order of the native COM vtables.
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(AudioFlow flow, uint mask, out IDeviceCollection devices);
    void GetDefaultAudioEndpoint();
    void GetDevice();
    [PreserveSig] int RegisterEndpointNotificationCallback(IDeviceNotifications client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IDeviceNotifications client);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IAudioDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioDevice
{
    [PreserveSig] int Activate(in Guid iid, uint clsContext, IntPtr activationParams,
        [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    void OpenPropertyStore();
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionManager
{
    void GetAudioSessionControl();
    void GetSimpleAudioVolume();
    [PreserveSig] int GetSessionEnumerator(out ISessionEnumerator sessions);
    [PreserveSig] int RegisterSessionNotification(ISessionCreatedNotifications client);
    [PreserveSig] int UnregisterSessionNotification(ISessionCreatedNotifications client);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, out IBaseSessionControl session);
}

[ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IBaseSessionControl { }

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionControl
{
    [PreserveSig] int GetState(out SessionState state);
    void GetDisplayName();
    void SetDisplayName();
    void GetIconPath();
    void SetIconPath();
    void GetGroupingParam();
    void SetGroupingParam();
    [PreserveSig] int RegisterAudioSessionNotification(ISessionNotifications client);
    [PreserveSig] int UnregisterAudioSessionNotification(ISessionNotifications client);
    void GetSessionIdentifier();
    [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetProcessId(out uint processId);
    [PreserveSig] int IsSystemSoundsSession();
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionVolume
{
    [PreserveSig] int SetMasterVolume(float level, in Guid eventContext);
    [PreserveSig] int GetMasterVolume(out float level);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionMeter
{
    [PreserveSig] int GetPeakValue(out float peak);
}

// The remaining interfaces are implemented by this app and called by Windows (IMMNotificationClient,
// IAudioSessionNotification and IAudioSessionEvents).
[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDeviceNotifications
{
    void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint state);
    void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    void OnDefaultDeviceChanged(AudioFlow flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? deviceId);
    void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
}

[ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionCreatedNotifications
{
    void OnSessionCreated(IBaseSessionControl session);
}

[ComImport, Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionNotifications
{
    void OnDisplayNameChanged([MarshalAs(UnmanagedType.LPWStr)] string? name, IntPtr eventContext);
    void OnIconPathChanged([MarshalAs(UnmanagedType.LPWStr)] string? path, IntPtr eventContext);
    void OnSimpleVolumeChanged(float volume, int mute, IntPtr eventContext);
    void OnChannelVolumeChanged(uint channelCount, IntPtr volumes, uint changedChannel, IntPtr eventContext);
    void OnGroupingParamChanged(IntPtr groupingParam, IntPtr eventContext);
    void OnStateChanged(SessionState state);
    void OnSessionDisconnected(DisconnectReason reason);
}
