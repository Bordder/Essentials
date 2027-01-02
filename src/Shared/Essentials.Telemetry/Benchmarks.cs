using System.Globalization;
using System.Text.Json;

namespace Essentials.Telemetry;

public sealed class BenchmarkRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Game { get; set; } = "";

    /// <summary>The settings that were used, in the person's words, such as "High, DLSS off".</summary>
    public string Label { get; set; } = "";
    public DateTime Started { get; set; }
    public double[] FrameMs { get; set; } = [];
    public KeyFigures Hardware { get; set; } = new();
    public Finding[] Findings { get; set; } = [];

    private FrameStats? _stats;
    public FrameStats? Stats() => _stats ??= FrameStats.From(FrameMs);
}

public enum RecorderState { Waiting, Recording, Done }

/// <summary>Decides what belongs to a run. It counts game time from the frames, so a slow PC gets the full length too.</summary>
public sealed class RunRecorder(double delaySeconds, double lengthSeconds)
{
    public const double GiveUpSeconds = 10;

    private readonly List<double> _frames = [];
    private double _recordedMs;
    private double _lastFrameAt;
    private bool _gotFrames;
    private bool _stopped;

    public RecorderState State { get; private set; } = RecorderState.Waiting;
    public IReadOnlyList<double> Frames => _frames;
    public double RecordedSeconds => _recordedMs / 1000;

    public void AddFrames(IEnumerable<double> frameMs)
    {
        if (State != RecorderState.Recording) return;
        foreach (var frame in frameMs)
        {
            if (lengthSeconds > 0 && _recordedMs + frame > lengthSeconds * 1000 + 0.001) { _stopped = true; return; }
            _frames.Add(frame);
            _recordedMs += frame;
            _gotFrames = true;
        }
    }

    public void Stop() => _stopped = true;

    /// <param name="seconds">Time since the person pressed start.</param>
    public RecorderState Tick(double seconds)
    {
        if (State == RecorderState.Waiting && !_stopped)
        {
            if (seconds < delaySeconds) return State;
            State = RecorderState.Recording;
            _lastFrameAt = seconds;
        }
        if (_gotFrames) { _lastFrameAt = seconds; _gotFrames = false; }
        if (_stopped || seconds - _lastFrameAt > GiveUpSeconds) State = RecorderState.Done;
        return State;
    }
}

/// <summary>One file per record, so a damaged file loses one and not all of them.</summary>
public abstract class RecordStore<T>(string folder, Func<T, Guid> id, Func<T, DateTime> started) where T : class
{
    /// <summary>Newest first.</summary>
    public IReadOnlyList<T> Load(Action<string> problem)
    {
        Directory.CreateDirectory(folder);
        var records = new List<T>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<T>(File.ReadAllText(file)) is { } record) records.Add(record);
            }
            catch (Exception error) when (error is JsonException or IOException)
            {
                problem($"Could not read {Path.GetFileName(file)}: {error.Message}");
            }
        }
        return [.. records.OrderByDescending(started)];
    }

    public void Save(T record)
    {
        Directory.CreateDirectory(folder);
        var file = PathOf(record);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(record));
        File.Move(file + ".tmp", file, overwrite: true);
    }

    public void Delete(T record) => File.Delete(PathOf(record));

    private string PathOf(T record) => Path.Combine(folder, $"{id(record):N}.json");
}

public sealed class RunStore(string folder) : RecordStore<BenchmarkRun>(folder, r => r.Id, r => r.Started);

public enum ChangeMeaning { None, Same, Better, Worse }

/// <param name="Changes">Difference from the first run, in percent unless <see cref="InDegrees"/>. Null for the first run itself.</param>
public sealed record ComparisonRow(string Name, string Format, bool HigherIsBetter, double?[] Values, double?[] Changes)
{
    /// <summary>Two runs of the same settings easily differ by this much.</summary>
    public const double NoisePercent = 2;

    /// <summary>A change smaller than this counts as none.</summary>
    public double Noise { get; init; } = NoisePercent;
    public bool InDegrees { get; init; }

    public static ComparisonRow Percent(string name, string format, bool higherIsBetter, double?[] values, double noise = NoisePercent) =>
        new(name, format, higherIsBetter, values,
            [.. values.Select((v, i) => i == 0 || v is null || values[0] is not > 0 ? null : (v / values[0] - 1) * 100)]) { Noise = noise };

    public ChangeMeaning Meaning(int run) => Changes[run] switch
    {
        null => ChangeMeaning.None,
        { } change when Math.Abs(change) < Noise => ChangeMeaning.Same,
        { } change => change > 0 == HigherIsBetter ? ChangeMeaning.Better : ChangeMeaning.Worse,
    };
}

public static class RunComparison
{
    public static IReadOnlyList<ComparisonRow> Of(IReadOnlyList<BenchmarkRun> runs)
    {
        var stats = runs.Select(r => r.Stats()).ToArray();
        return
        [
            Row("Average FPS", "0.0", true, s => s.AverageFps),
            Row("1% low FPS", "0.0", true, s => s.Low1Fps),
            Row("0.1% low FPS", "0.0", true, s => s.Low01Fps),
            Row("Typical frame", "0.0 ms", false, s => s.MedianMs),
            Row("Slowest frame", "0.0 ms", false, s => s.WorstMs),
            // A percentage of a percentage misleads, and it often starts at zero, so this one shows no change.
            new("Time in stutter", "0.0' %'", false, [.. stats.Select(s => s?.StutterPercent)], new double?[runs.Count]),
        ];

        ComparisonRow Row(string name, string format, bool higherIsBetter, Func<FrameStats, double> pick) =>
            ComparisonRow.Percent(name, format, higherIsBetter, [.. stats.Select(s => s is null ? (double?)null : pick(s))]);
    }
}

public static class RunCheck
{
    private const double ShortSeconds = 20;
    private const double FreezeMs = 1000;
    private const double RepeatPercent = 5;

    public static IReadOnlyList<string> Problems(BenchmarkRun run)
    {
        if (run.Stats() is not { } stats) return ["No frames were recorded."];
        var problems = new List<string>();
        if (stats.Seconds < ShortSeconds)
            problems.Add($"This run is short ({stats.Seconds:0} s). Record at least {ShortSeconds:0} seconds, or the lows mean little.");
        if (run.FrameMs.Count(ms => ms >= FreezeMs) is > 0 and var freezes)
            problems.Add($"The game froze for over a second {(freezes == 1 ? "once" : $"{freezes} times")}. If that was a loading screen, record again without it.");
        if (stats.Frames < 1000)
            problems.Add("Fewer than 1000 frames, so the 0.1% low is a single frame.");
        return problems;
    }

    /// <summary>Runs with the same label should agree. When they do not, comparing labels proves little.</summary>
    public static string? RepeatProblem(BenchmarkRun run, IEnumerable<BenchmarkRun> others)
    {
        if (run.Label.Length == 0 || run.Stats() is not { } stats) return null;
        var averages = others.Where(o => o.Id != run.Id && o.Game == run.Game && o.Label.Equals(run.Label, StringComparison.OrdinalIgnoreCase))
            .Select(o => o.Stats()?.AverageFps).OfType<double>().Append(stats.AverageFps).ToArray();
        var spread = (averages.Max() / averages.Min() - 1) * 100;
        return averages.Length > 1 && spread > RepeatPercent
            ? $"Your runs labelled \"{run.Label}\" differ by {spread:0}%. Play the same section each time, or small gains can't be trusted."
            : null;
    }
}

public static class RunExport
{
    public static void Frames(BenchmarkRun run, TextWriter writer)
    {
        writer.WriteLine("Time (s),Frame time (ms)");
        double time = 0;
        foreach (var ms in run.FrameMs)
        {
            time += ms;
            writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{time / 1000:F4},{ms:F4}"));
        }
    }
}
