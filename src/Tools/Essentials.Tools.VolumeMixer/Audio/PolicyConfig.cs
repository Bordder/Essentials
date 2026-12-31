using System.Runtime.InteropServices;

namespace Essentials.Tools.VolumeMixer.Audio;

/// <summary>
/// Changes the default output device. Windows has no documented call for this. This is the one the
/// Sound control panel uses, and it has kept the same shape since Windows 7.
/// </summary>
internal static class DefaultDevice
{
    public static void Set(string deviceId, bool includeCalls)
    {
        object? policy = null;
        try
        {
            policy = new PolicyConfigClient();
            var config = (IPolicyConfig)policy;
            config.SetDefaultEndpoint(deviceId, DeviceRole.Console);
            config.SetDefaultEndpoint(deviceId, DeviceRole.Multimedia);
            if (includeCalls) config.SetDefaultEndpoint(deviceId, DeviceRole.Communications);
        }
        catch (Exception error) when (error is COMException or InvalidCastException or ArgumentException)
        {
            throw new AudioException("Windows didn't let Essentials change the output device. Change it from the speaker icon by the clock.", error);
        }
        finally
        {
            if (policy is not null) Marshal.ReleaseComObject(policy);
        }
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClient;

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, DeviceRole role);
    }
}

/// <summary>
/// Sends one app to its own output device, the way the Windows Settings page does. Also undocumented.
/// The audio service does the work: the app's own process is never opened or touched.
/// </summary>
internal sealed unsafe class AppRouting : IDisposable
{
    // .NET cannot marshal this WinRT interface, so it is called by position in its method table.
    // 3 IUnknown methods, 3 IInspectable methods and 19 that are not needed come first.
    private const int SetSlot = 25;
    private const int GetSlot = 26;

    private static readonly Guid[] Interfaces =
    [
        new("ab3d4648-e242-459f-b02f-541c70306324"), // Windows 11 and late Windows 10
        new("2a59116d-6c4f-45e0-a74f-707e3fef9258"), // Windows 10 before that
    ];

    private nint _factory;

    private AppRouting(nint factory) => _factory = factory;

    /// <summary>Null when this Windows version does not have it. The mixer then hides the choice.</summary>
    public static AppRouting? TryCreate(Action<string, Exception?> log)
    {
        var result = 0;
        try
        {
            using var name = new WinString("Windows.Media.Internal.AudioPolicyConfig");
            foreach (var id in Interfaces)
            {
                result = RoGetActivationFactory(name.Handle, id, out var factory);
                if (result >= 0 && factory != 0) return new AppRouting(factory);
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            log("Per-app output devices are not available", error);
            return null;
        }
        log($"Per-app output devices are not available (0x{result:X8})", null);
        return null;
    }

    public string? Get(uint processId)
    {
        nint text = 0;
        var get = (delegate* unmanaged[Stdcall]<nint, uint, DataFlow, DeviceRole, nint*, int>)Slot(GetSlot);
        if (get(_factory, processId, DataFlow.Render, DeviceRole.Multimedia, &text) < 0) return null;
        return MixerLogic.FromDevicePath(WinString.Take(text));
    }

    /// <summary>A null device puts the app back on the Windows default.</summary>
    public int Set(uint processId, string? deviceId)
    {
        using var path = new WinString(deviceId is null ? "" : MixerLogic.ToDevicePath(deviceId));
        var set = (delegate* unmanaged[Stdcall]<nint, uint, DataFlow, DeviceRole, nint, int>)Slot(SetSlot);
        var first = set(_factory, processId, DataFlow.Render, DeviceRole.Multimedia, path.Handle);
        var second = set(_factory, processId, DataFlow.Render, DeviceRole.Console, path.Handle);
        return first < 0 ? first : second;
    }

    public void Dispose()
    {
        if (_factory != 0) Marshal.Release(_factory);
        _factory = 0;
    }

    private void* Slot(int index) => (*(void***)_factory)[index];

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(nint className, in Guid interfaceId, out nint factory);

    private readonly struct WinString : IDisposable
    {
        public WinString(string text)
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(text, text.Length, out var handle));
            Handle = handle;
        }

        public nint Handle { get; }

        public void Dispose() => _ = WindowsDeleteString(Handle);

        public static string? Take(nint handle)
        {
            if (handle == 0) return null;
            var text = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(handle, out var length), length);
            _ = WindowsDeleteString(handle);
            return text;
        }

        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string text, int length, out nint handle);

        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(nint handle);

        [DllImport("combase.dll")]
        private static extern nint WindowsGetStringRawBuffer(nint handle, out int length);
    }
}
