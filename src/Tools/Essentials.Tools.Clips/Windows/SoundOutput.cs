using System.Diagnostics;
using System.Runtime.InteropServices;
using Essentials.Tools.Clips.Engine;

namespace Essentials.Tools.Clips.Windows;

/// <summary>Plays sound on the default device and follows it when it changes.</summary>
public sealed class SoundOutput : IAudioOutput
{
    private const int Rate = 48000;
    private const double DeviceBuffer = 0.1;

    private readonly float[] _ring = new float[Rate * 2 * 2];
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Action<string> _log;
    private readonly Thread _thread;
    private long _written, _read;    // in frames
    private int _inDevice;           // frames, when last asked
    private long _inDeviceAt;
    private bool _paused = true, _clear, _running, _quit;
    private volatile bool _works;
    private volatile float _volume = 1;
    private readonly ManualResetEventSlim _tried = new(false);

    public SoundOutput(Action<string> log)
    {
        _log = log;
        _thread = new Thread(Run) { Name = "Clips speaker", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        // The player asks right away whether there is sound at all.
        _tried.Wait(1500);
    }

    public bool Works => _works;
    public float Volume { set => _volume = value; }
    public bool Paused { set { lock (_gate) _paused = value; _wake.Set(); } }

    public double Buffered
    {
        get
        {
            lock (_gate)
            {
                double device = _inDevice;
                if (_running) device = Math.Max(0, device - Stopwatch.GetElapsedTime(_inDeviceAt).TotalSeconds * Rate);
                return (_written - _read + device) / Rate;
            }
        }
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        while (samples.Length > 0)
        {
            lock (_gate)
            {
                if (_quit || !_works) return;
                var frames = (int)Math.Min(samples.Length / 2, _ring.Length / 2 - (_written - _read));
                for (var i = 0; i < frames; i++)
                {
                    var slot = (int)((_written + i) % (_ring.Length / 2)) * 2;
                    _ring[slot] = samples[i * 2];
                    _ring[slot + 1] = samples[i * 2 + 1];
                }
                _written += frames;
                samples = samples[(frames * 2)..];
                if (samples.Length > 0 && _paused) return;
            }
            if (samples.Length > 0) Thread.Sleep(5);
        }
    }

    public void Clear()
    {
        lock (_gate) { _read = _written = 0; _inDevice = 0; _clear = true; }
        _wake.Set();
    }

    private void Run()
    {
        string? lastProblem = null;
        while (true)
        {
            lock (_gate) if (_quit) return;
            try { Play(); lastProblem = null; }
            catch (Exception error) when (error is COMException or InvalidCastException or UnauthorizedAccessException)
            {
                if (lastProblem != error.Message) _log($"Speaker: {error.Message}");
                lastProblem = error.Message;
            }
            lock (_gate) { _works = false; _running = false; _inDevice = 0; _read = _written = 0; }
            _tried.Set();
            _wake.WaitOne(500);
        }
    }

    private unsafe void Play()
    {
        var device = Wasapi.DefaultDevice(Wasapi.Render);
        if (device is null) return;
        var openId = Wasapi.Id(device);
        var client = Wasapi.Open(device, 0, DeviceBuffer);
        Wasapi.IAudioRenderClient? render = null;
        try
        {
            render = Wasapi.Service<Wasapi.IAudioRenderClient>(client);
            Marshal.ThrowExceptionForHR(client.GetBufferSize(out var size));
            _works = true;
            _tried.Set();
            var check = Stopwatch.StartNew();
            var started = false;
            while (true)
            {
                bool paused, clear;
                lock (_gate)
                {
                    if (_quit) return;
                    (paused, clear) = (_paused, _clear);
                    _clear = false;
                }
                if ((paused || clear) && started)
                {
                    Marshal.ThrowExceptionForHR(client.Stop());
                    started = false;
                    lock (_gate) _running = false;
                }
                if (clear) client.Reset();

                Marshal.ThrowExceptionForHR(client.GetCurrentPadding(out var padding));
                lock (_gate)
                {
                    var frames = (int)Math.Min(size - padding, _written - _read);
                    if (_clear) frames = 0;
                    if (frames > 0)
                    {
                        Marshal.ThrowExceptionForHR(render.GetBuffer(frames, out var data));
                        var target = (float*)data;
                        var volume = _volume;
                        for (var i = 0; i < frames; i++)
                        {
                            var slot = (int)((_read + i) % (_ring.Length / 2)) * 2;
                            target[i * 2] = AudioLane.Limit(_ring[slot] * volume);
                            target[i * 2 + 1] = AudioLane.Limit(_ring[slot + 1] * volume);
                        }
                        _read += frames;
                        Marshal.ThrowExceptionForHR(render.ReleaseBuffer(frames, 0));
                    }
                    _inDevice = padding + Math.Max(0, frames);
                    _inDeviceAt = Stopwatch.GetTimestamp();
                }
                if (!paused && !started && _inDevice > 0)
                {
                    Marshal.ThrowExceptionForHR(client.Start());
                    started = true;
                    lock (_gate) { _running = true; _inDeviceAt = Stopwatch.GetTimestamp(); }
                }
                _wake.WaitOne(10);
                if (check.Elapsed.TotalSeconds > 1)
                {
                    check.Restart();
                    if (Wasapi.Id(Wasapi.DefaultDevice(Wasapi.Render)) is { } id && id != openId) return;
                }
            }
        }
        finally
        {
            client.Stop();
            if (render is not null) Marshal.FinalReleaseComObject(render);
            Marshal.FinalReleaseComObject(client);
        }
    }

    public void Dispose()
    {
        lock (_gate) _quit = true;
        _wake.Set();
        if (_thread.Join(2000)) { _wake.Dispose(); _tried.Dispose(); }
    }
}
