using System.Runtime.InteropServices;
using Essentials.Core;

namespace Essentials.Tools.Clips.Windows;

public sealed record SoundDevice(string Id, string Name);

/// <summary>
/// The parts of Windows' sound interface that recording and playback need. These objects must
/// stay on the thread that made them, so each user below runs a thread of its own.
/// </summary>
internal static class Wasapi
{
    public const int Render = 0, Capture = 1;
    public const int Loopback = 0x00020000, EventCallback = 0x00040000;
    public const int Convert = unchecked((int)0x80000000), GoodConversion = 0x08000000;
    public const int BufferSilent = 2, BufferTimestampError = 4;
    private const int StgmRead = 0, AllContexts = 0x17;
    private static readonly Guid DeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    public static IMMDevice? DefaultDevice(int flow)
    {
        var enumerator = ComObjects.Create<IMMDeviceEnumerator>(DeviceEnumerator);
        // Role 0 is the everyday default. Role 2 is the separate one for calls.
        return enumerator.GetDefaultAudioEndpoint(flow, 0, out var device) == 0 ? device : null;
    }

    public static IMMDevice? Device(string id)
    {
        var enumerator = ComObjects.Create<IMMDeviceEnumerator>(DeviceEnumerator);
        return enumerator.GetDevice(id, out var device) == 0 ? device : null;
    }

    public static string? Id(IMMDevice? device)
    {
        if (device is null || device.GetId(out var text) != 0) return null;
        var id = Marshal.PtrToStringUni(text);
        Marshal.FreeCoTaskMem(text);
        return id;
    }

    public static List<SoundDevice> Microphones()
    {
        var found = new List<SoundDevice>();
        var enumerator = ComObjects.Create<IMMDeviceEnumerator>(DeviceEnumerator);
        if (enumerator.EnumAudioEndpoints(Capture, 1 /* active */, out var devices) != 0) return found;
        devices.GetCount(out var count);
        for (var i = 0; i < count; i++)
        {
            if (devices.Item(i, out var device) != 0 || Id(device) is not { } id) continue;
            found.Add(new SoundDevice(id, Name(device) ?? $"Microphone {i + 1}"));
        }
        return found;
    }

    private static string? Name(IMMDevice device)
    {
        if (device.OpenPropertyStore(StgmRead, out var store) != 0) return null;
        var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
        if (store.GetValue(ref key, out var value) != 0) return null;
        try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; }
        finally { PropVariantClear(ref value); }
    }

    /// <summary>Opens a device for 48 kHz stereo floats. Windows converts from whatever the device really uses.</summary>
    public static IAudioClient Open(IMMDevice device, int flags, double bufferSeconds)
    {
        var id = typeof(IAudioClient).GUID;
        Marshal.ThrowExceptionForHR(device.Activate(ref id, AllContexts, 0, out var client));
        var audio = (IAudioClient)client;
        try { Initialize(audio, flags | GoodConversion, bufferSeconds); }
        catch { Marshal.FinalReleaseComObject(audio); throw; }
        return audio;
    }

    private static void Initialize(IAudioClient audio, int flags, double bufferSeconds)
    {
        var format = new WaveFormat { Tag = 3, Channels = 2, Rate = 48000, BytesPerSecond = 48000 * 8, BlockAlign = 8, Bits = 32 };
        Marshal.ThrowExceptionForHR(audio.Initialize(0, flags | Convert, (long)(bufferSeconds * 1e7), 0, ref format, 0));
    }

    public static T Service<T>(IAudioClient client) where T : class
    {
        var id = typeof(T).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref id, out var service));
        return (T)service;
    }

    /// <summary>
    /// The sound of one app and nothing else. This asks Windows' sound service for a copy of
    /// what the app already plays. It does not open or touch the app.
    /// </summary>
    public static unsafe IAudioClient OpenApp(int processId, nint wakeEvent)
    {
        var parameters = new ActivationParameters { Type = 1, ProcessId = processId, Mode = 0 };
        var variant = new PropVariant { Type = 65 /* VT_BLOB */, BlobSize = sizeof(ActivationParameters), BlobData = (nint)(&parameters) };
        var handler = new ActivationHandler();
        var id = typeof(IAudioClient).GUID;
        Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref id, (nint)(&variant), handler, out _));
        if (!handler.Done.Wait(TimeSpan.FromSeconds(3))) throw new TimeoutException("Windows did not answer the request for one app's sound.");
        var audio = handler.Done.Result;
        Initialize(audio, Loopback | EventCallback, 0.2);
        Marshal.ThrowExceptionForHR(audio.SetEventHandle(wakeEvent));
        return audio;
    }

    private sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        private readonly TaskCompletionSource<IAudioClient> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IAudioClient> Done => _done.Task;

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            try
            {
                Marshal.ThrowExceptionForHR(operation.GetActivateResult(out var result, out var client));
                Marshal.ThrowExceptionForHR(result);
                _done.TrySetResult((IAudioClient)client);
            }
            catch (Exception error) { _done.TrySetException(error); }
            return 0;
        }
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid id, nint parameters,
        IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParameters { public int Type, ProcessId, Mode; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
        [FieldOffset(8)] public int BlobSize;
        [FieldOffset(16)] public nint BlobData;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PropertyKey { public Guid Format; public int Id; }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormat { public ushort Tag, Channels; public int Rate, BytesPerSecond; public ushort BlockAlign, Bits, Extra; }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int contexts, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object client);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId(out nint id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, ref WaveFormat format, nint session);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int mode, nint format, nint closest);
        [PreserveSig] int GetMixFormat(out nint format);
        [PreserveSig] int GetDevicePeriod(out long period, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(nint handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out int frames, out int flags, out long position, out long time);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(int frames, out nint data);
        [PreserveSig] int ReleaseBuffer(int frames, int flags);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client);
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject;
}
