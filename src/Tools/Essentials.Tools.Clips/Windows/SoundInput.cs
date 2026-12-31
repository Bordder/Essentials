using System.Diagnostics;
using System.Runtime.InteropServices;
using Essentials.Tools.Clips.Engine;

namespace Essentials.Tools.Clips.Windows;

public enum SoundInputKind { Everything, OneApp, Microphone }

/// <summary>
/// Listens to the speakers, to one app or to a microphone. When the default device changes, for
/// example because a headset was plugged in, it moves along with it.
/// </summary>
public sealed class SoundInput(SoundInputKind kind, string? deviceId, int processId, Action<string> log) : IAudioInput
{
    private static readonly TimeSpan CheckDevice = TimeSpan.FromSeconds(1);

    private readonly ManualResetEvent _stop = new(false);
    private readonly AutoResetEvent _data = new(false);
    private Thread? _thread;

    /// <summary>Set when recording one app's sound is not possible here and everything is recorded instead.</summary>
    public bool FellBack { get; private set; }

    public void Start(AudioLane lane, Func<long, double> clock)
    {
        _thread = new Thread(() => Run(lane, clock)) { Name = $"Clips {kind}", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Run(AudioLane lane, Func<long, double> clock)
    {
        var use = kind;
        string? lastProblem = null;
        var wait = 500;
        while (!_stop.WaitOne(0))
        {
            try
            {
                Listen(use, lane, clock);
                lastProblem = null;
                wait = 500;
            }
            catch (Exception error) when (error is COMException or TimeoutException or InvalidCastException or UnauthorizedAccessException or EntryPointNotFoundException)
            {
                if (use == SoundInputKind.OneApp)
                {
                    log($"Can't record only this app's sound, so everything is recorded: {error.Message}");
                    FellBack = true;
                    use = SoundInputKind.Everything;
                    continue;
                }
                if (lastProblem != error.Message) log($"{kind} sound: {error.Message}");
                lastProblem = error.Message;
                wait = Math.Min(wait * 2, 8000);
            }
            _stop.WaitOne(wait);
        }
    }

    /// <summary>Returns when the device is gone or is no longer the default one.</summary>
    private unsafe void Listen(SoundInputKind use, AudioLane lane, Func<long, double> clock)
    {
        Wasapi.IAudioClient client;
        string? openId = null;
        var flow = use == SoundInputKind.Microphone ? Wasapi.Capture : Wasapi.Render;
        var follow = use != SoundInputKind.OneApp && deviceId is null;
        if (use == SoundInputKind.OneApp)
        {
            client = Wasapi.OpenApp(processId, _data.SafeWaitHandle.DangerousGetHandle());
        }
        else
        {
            var device = (deviceId is null ? null : Wasapi.Device(deviceId)) ?? Wasapi.DefaultDevice(flow);
            if (device is null) return;
            openId = Wasapi.Id(device);
            client = Wasapi.Open(device, flow == Wasapi.Render ? Wasapi.Loopback : 0, 0.2);
        }

        Wasapi.IAudioCaptureClient? capture = null;
        var silence = Array.Empty<float>();
        try
        {
            capture = Wasapi.Service<Wasapi.IAudioCaptureClient>(client);
            Marshal.ThrowExceptionForHR(client.Start());
            var check = Stopwatch.StartNew();
            WaitHandle[] waits = [_stop, _data];
            while (WaitHandle.WaitAny(waits, 10) != 0)
            {
                while (true)
                {
                    Marshal.ThrowExceptionForHR(capture.GetNextPacketSize(out var waiting));
                    if (waiting == 0) break;
                    Marshal.ThrowExceptionForHR(capture.GetBuffer(out var data, out var frames, out var flags, out _, out var time));
                    // Windows says when the first sample was heard, in units of 100 ns on the same clock as Stopwatch.
                    var now = Stopwatch.GetTimestamp();
                    var heard = clock((long)(time * (Stopwatch.Frequency / 1e7)));
                    var current = clock(now);
                    if ((flags & Wasapi.BufferTimestampError) != 0 || time <= 0 || Math.Abs(heard - current) > 1) heard = current - frames / 48000.0;
                    if ((flags & Wasapi.BufferSilent) != 0)
                    {
                        if (silence.Length < frames * 2) silence = new float[frames * 2];
                        lane.Write(heard, silence.AsSpan(0, frames * 2));
                    }
                    else lane.Write(heard, new ReadOnlySpan<float>((void*)data, frames * 2));
                    Marshal.ThrowExceptionForHR(capture.ReleaseBuffer(frames));
                }
                if (follow && check.Elapsed > CheckDevice)
                {
                    check.Restart();
                    if (Wasapi.Id(Wasapi.DefaultDevice(flow)) is { } id && id != openId) return;
                }
            }
        }
        finally
        {
            client.Stop();
            if (capture is not null) Marshal.FinalReleaseComObject(capture);
            Marshal.FinalReleaseComObject(client);
        }
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread?.Join(2000) != false) { _stop.Dispose(); _data.Dispose(); }
    }
}
