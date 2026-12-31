using System.Runtime.InteropServices;

namespace Essentials.Tools.VolumeMixer.Audio;

// Microsoft's documented audio interfaces. Method order is the contract, so unused methods stay as placeholders.

internal enum DataFlow { Render = 0 }

internal enum DeviceRole { Console = 0, Multimedia = 1, Communications = 2 }

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumerator;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(DataFlow flow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(DataFlow flow, DeviceRole role, out IMMDevice device);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    void GetCount(out int count);
    void Item(int index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    void Activate(in Guid interfaceId, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    void OpenPropertyStore(int access, out IPropertyStore store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    void GetCount(out int count);
    void GetAt(int index, out PropertyKey key);
    void GetValue(in PropertyKey key, out PropVariant value);
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct PropertyKey(Guid format, int id)
{
    public readonly Guid Format = format;
    public readonly int Id = id;

    public static readonly PropertyKey FriendlyName = new(new("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    private readonly ushort _type;
    private readonly ushort _reserved1, _reserved2, _reserved3;
    private readonly nint _value;
    private readonly nint _more;

    /// <summary>Reads a text value and frees it.</summary>
    public string? TakeText()
    {
        const ushort wideText = 31;
        var text = _type == wideText ? Marshal.PtrToStringUni(_value) : null;
        _ = PropVariantClear(ref this);
        return text;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    void GetAudioSessionControl();
    void GetSimpleAudioVolume();
    void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    void GetCount(out int count);
    void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}

internal enum SessionState { Inactive = 0, Active = 1, Expired = 2 }

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    void GetState(out SessionState state);
    void GetDisplayName();
    void SetDisplayName();
    void GetIconPath();
    void SetIconPath();
    void GetGroupingParam();
    void SetGroupingParam();
    void RegisterAudioSessionNotification();
    void UnregisterAudioSessionNotification();
    void GetSessionIdentifier();
    void GetSessionInstanceIdentifier();
    [PreserveSig] int GetProcessId(out uint processId);
    [PreserveSig] int IsSystemSoundsSession();
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    void SetMasterVolume(float level, in Guid context);
    void GetMasterVolume(out float level);
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, in Guid context);
    void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    void GetPeakValue(out float peak);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    void RegisterControlChangeNotify();
    void UnregisterControlChangeNotify();
    void GetChannelCount();
    void SetMasterVolumeLevel();
    void SetMasterVolumeLevelScalar(float level, in Guid context);
    void GetMasterVolumeLevel();
    void GetMasterVolumeLevelScalar(out float level);
    void SetChannelVolumeLevel();
    void SetChannelVolumeLevelScalar();
    void GetChannelVolumeLevel();
    void GetChannelVolumeLevelScalar();
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, in Guid context);
    void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
}
