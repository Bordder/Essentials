using System.Diagnostics;
using Essentials.Telemetry;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace Essentials.Helper;

/// <summary>
/// Listens to the present events that Windows itself writes, which is where PresentMon gets them too.
/// Nothing here opens, reads or changes a game. The event numbers come from PresentMon's published headers.
/// </summary>
internal sealed class FrameTrace : IDisposable
{
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");

    private const int DxgiPresent = 42, DxgiPresentOverlay = 55, D3D9Present = 1, KernelPresent = 184;
    private const int DxgiPresentTest = 1; // the program only asks whether it could present
    private const ulong DxgiEvents = 0x8000000000000002, D3D9Events = 0x8000000000000002, KernelPresents = 0x8000001;

    private readonly TraceEventSession _session;
    private readonly PresentFilter _filter = new();
    private readonly Lock _lock = new();
    private double _lastEventMs;
    private long _lastEventAt = Stopwatch.GetTimestamp();
    private Exception? _failure;

    public FrameTrace()
    {
        // A fixed name, so a session left behind by a crash is replaced and never piles up.
        _session = new TraceEventSession("EssentialsFrameTimes") { StopOnDispose = true, BufferSizeMB = 32 };
        try
        {
            _session.Source.AllEvents += OnEvent;
            Enable(Dxgi, DxgiEvents, DxgiPresent, DxgiPresentOverlay);
            Enable(D3D9, D3D9Events, D3D9Present);
            Enable(DxgKrnl, KernelPresents, KernelPresent);
        }
        catch
        {
            _session.Dispose();
            throw;
        }
        new Thread(Process) { IsBackground = true, Name = "Frame events" }.Start();
    }

    /// <summary>The events' own clock, carried on from the newest event.</summary>
    public double NowMs
    {
        get { lock (_lock) return _lastEventMs + Stopwatch.GetElapsedTime(_lastEventAt).TotalMilliseconds; }
    }

    public FrameBatch[] Take()
    {
        if (Volatile.Read(ref _failure) is { } failure) throw new InvalidOperationException(failure.Message, failure);
        _session.Flush(); // otherwise Windows holds events for a second
        lock (_lock) return _filter.Drain();
    }

    public void Dispose() => _session.Dispose();

    private void Enable(Guid provider, ulong keywords, params int[] events) =>
        _session.EnableProvider(provider, TraceEventLevel.Verbose, keywords, new TraceEventProviderOptions { EventIDsToEnable = events });

    private void Process()
    {
        try { _session.Source.Process(); }
        catch (Exception error) { Volatile.Write(ref _failure, error); }
    }

    private void OnEvent(TraceEvent data)
    {
        var id = (int)data.ID;
        if (data.ProviderGuid == DxgKrnl)
        {
            if (id != KernelPresent) return;
            lock (_lock)
            {
                Mark(data);
                _filter.Kernel(data.ProcessID, data.TimeStampRelativeMSec);
            }
            return;
        }

        var dxgi = data.ProviderGuid == Dxgi && (id == DxgiPresent || id == DxgiPresentOverlay);
        if (!dxgi && !(data.ProviderGuid == D3D9 && id == D3D9Present)) return;

        // Both start with the swap chain's address, then 32 bits of flags.
        var payload = data.EventData();
        var pointer = data.PointerSize;
        if (payload.Length < pointer + 4) return;
        if (dxgi && (BitConverter.ToInt32(payload, pointer) & DxgiPresentTest) != 0) return;
        var swapChain = pointer == 8 ? BitConverter.ToUInt64(payload) : BitConverter.ToUInt32(payload);
        lock (_lock)
        {
            Mark(data);
            _filter.Runtime(data.ProcessID, swapChain, data.TimeStampRelativeMSec);
        }
    }

    private void Mark(TraceEvent data)
    {
        _lastEventMs = data.TimeStampRelativeMSec;
        _lastEventAt = Stopwatch.GetTimestamp();
    }
}
