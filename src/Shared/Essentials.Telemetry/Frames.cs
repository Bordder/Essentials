namespace Essentials.Telemetry;

/// <summary>When one program handed frames to Windows, in milliseconds on the helper's clock.</summary>
/// <param name="Stream">The swap chain, so two windows of one program stay apart.</param>
public sealed record FrameBatch(int ProcessId, ulong Stream, double[] TimesMs)
{
    public bool Equals(FrameBatch? other) =>
        other is not null && ProcessId == other.ProcessId && Stream == other.Stream && TimesMs.SequenceEqual(other.TimesMs);

    public override int GetHashCode() => HashCode.Combine(ProcessId, Stream, TimesMs.Length);
}

/// <summary>
/// Collects present events. DirectX programs report their own. Vulkan and OpenGL programs do not, so those are
/// counted from the graphics kernel, which would count DirectX programs a second time.
/// </summary>
public sealed class PresentFilter
{
    public const ulong KernelStream = 0;
    public const double RuntimeMemoryMs = 2000;

    private readonly Dictionary<int, double> _lastRuntime = [];
    private readonly Dictionary<(int Process, ulong Stream), List<double>> _pending = [];

    public void Runtime(int processId, ulong swapChain, double timeMs)
    {
        _lastRuntime[processId] = timeMs;
        Add(processId, swapChain, timeMs);
    }

    public void Kernel(int processId, double timeMs)
    {
        if (_lastRuntime.TryGetValue(processId, out var last) && timeMs - last <= RuntimeMemoryMs) return;
        Add(processId, KernelStream, timeMs);
    }

    public FrameBatch[] Drain()
    {
        FrameBatch[] batches = [.. _pending.Select(p => new FrameBatch(p.Key.Process, p.Key.Stream, [.. p.Value]))];
        _pending.Clear();
        return batches;
    }

    private void Add(int processId, ulong stream, double timeMs)
    {
        if (!_pending.TryGetValue((processId, stream), out var times)) _pending[(processId, stream)] = times = [];
        times.Add(timeMs);
    }
}

/// <param name="FrameMs">The average frame time over the same second as <paramref name="Fps"/>.</param>
/// <param name="Recent">Frame times of the last five seconds, oldest first.</param>
public sealed record LiveFrames(double Fps, double FrameMs, double Low1Fps, IReadOnlyList<double> Recent);

/// <summary>Holds the last seconds of every program's frames. Call it from one thread.</summary>
public sealed class FrameHub
{
    private const double KeepMs = 10_000;
    private const double GraphMs = 5_000;
    private const double RateMs = 1_000;
    private const double QuietMs = 2_000;

    private readonly Dictionary<int, Program> _programs = [];
    private readonly List<Listener> _listeners = [];
    private double _now;

    public void Add(IReadOnlyList<FrameBatch> batches, double nowMs)
    {
        _now = nowMs;
        foreach (var batch in batches)
        {
            if (!_programs.TryGetValue(batch.ProcessId, out var program)) _programs[batch.ProcessId] = program = new Program();
            if (!program.Streams.TryGetValue(batch.Stream, out var stream)) program.Streams[batch.Stream] = stream = new Stream();
            // Windows delivers events from different processor cores slightly out of order.
            double[] times = [.. batch.TimesMs.Order().SkipWhile(t => stream.Times.Count > 0 && t <= stream.Times[^1])];
            stream.Fresh = stream.Times.Count == 0 ? times.Length - 1 : times.Length;
            stream.Times.AddRange(times);
        }

        foreach (var (id, program) in _programs.ToArray())
        {
            foreach (var (key, stream) in program.Streams.ToArray())
            {
                // Keep two frames whatever their age, so a slideshow still has a frame time.
                var old = stream.Times.FindIndex(t => t >= nowMs - KeepMs);
                if (old < 0) { program.Streams.Remove(key); continue; }
                if (old > 1 && stream.Times.Count - old > stream.Fresh) stream.Times.RemoveRange(0, old - 1);
            }
            if (program.Streams.Count == 0) { _programs.Remove(id); continue; }
            program.PickMain(nowMs);
        }

        foreach (var listener in _listeners.ToArray())
            if (_programs.GetValueOrDefault(listener.ProcessId)?.Main is { Fresh: > 0 } main)
                listener.Got(main.Intervals(main.Times.Count - main.Fresh));
        foreach (var stream in _programs.Values.SelectMany(p => p.Streams.Values)) stream.Fresh = 0;
    }

    /// <summary>Null when the program is not drawing, or the helper stopped.</summary>
    public LiveFrames? Live(int processId)
    {
        if (_programs.GetValueOrDefault(processId)?.Main is not { } main || main.Times.Count < 2) return null;
        var last = main.Times[^1];
        if (_now - last > QuietMs) return null;

        var from = main.Times.FindIndex(t => t >= last - RateMs - 0.001);
        if (from == main.Times.Count - 1) from--;
        // Programs outside games stop drawing when nothing changes. Start after the last such pause.
        var start = main.Times.Count - 1;
        while (start > 0 && main.Times[start] - main.Times[start - 1] <= QuietMs) start--;
        if (start == main.Times.Count - 1) return null;
        from = Math.Max(from, start);

        var sorted = main.Intervals(start + 1);
        Array.Sort(sorted);
        var frameMs = (last - main.Times[from]) / (main.Times.Count - 1 - from);
        var graph = Math.Max(start + 1, main.Times.FindIndex(t => t >= last - GraphMs));
        return new LiveFrames(1000 / frameMs, frameMs, FrameStats.Low(sorted, 100), main.Intervals(graph));
    }

    public void Clear() => _programs.Clear();

    /// <summary>Sends every new frame time of a program's main stream to <paramref name="got"/> until disposed.</summary>
    public IDisposable Listen(int processId, Action<double[]> got)
    {
        var listener = new Listener(this, processId, got);
        _listeners.Add(listener);
        return listener;
    }

    private sealed record Listener(FrameHub Hub, int ProcessId, Action<double[]> Got) : IDisposable
    {
        public void Dispose() => Hub._listeners.Remove(this);
    }

    private sealed class Stream
    {
        public readonly List<double> Times = [];

        /// <summary>How many of the newest frame times nobody has been told about.</summary>
        public int Fresh;

        public double[] Intervals(int from)
        {
            from = Math.Max(1, from);
            var result = new double[Math.Max(0, Times.Count - from)];
            for (var i = 0; i < result.Length; i++) result[i] = Times[from + i] - Times[from + i - 1];
            return result;
        }

        public int Since(double time) => Times[^1] < time ? 0 : Times.Count - Times.FindIndex(t => t >= time);
    }

    private sealed class Program
    {
        public readonly Dictionary<ulong, Stream> Streams = [];
        public Stream? Main;

        /// <summary>The busiest stream wins, but only by a clear margin, so the choice does not flicker.</summary>
        public void PickMain(double now)
        {
            if (Main is not null && !Streams.ContainsValue(Main)) Main = null;
            foreach (var stream in Streams.Values)
                if (Main is null || stream.Since(now - RateMs) > Main.Since(now - RateMs) * 1.2) Main = stream;
        }
    }
}
