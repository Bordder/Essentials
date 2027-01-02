namespace Essentials.Telemetry;

/// <summary>Why a session has no frame rate.</summary>
public enum FpsMissing { None, NoPermission, AntiCheat, Refused, NoFrames }

/// <param name="AtSeconds">How far into the played time it happened.</param>
public sealed record Stutter(double AtSeconds, double Ms);

/// <param name="FromSeconds">How far into the played time this stretch began.</param>
public sealed record FpsPoint(double FromSeconds, double Fps);

/// <param name="Seconds">Time the frame rate was read for. Less than the session when it started late.</param>
/// <param name="Stutters">Hitches a person would notice. Several within a second count once.</param>
/// <param name="Pauses">Times the game drew nothing for over a second. Those are left out of everything else.</param>
public sealed record SessionFps(
    double Seconds, double AverageFps, double Low1Fps, double Low01Fps,
    int Stutters, int Pauses, Stutter[] Worst, FpsPoint[] Timeline)
{
    public double StuttersPerHour => Stutters * 3600 / Seconds;
}

/// <summary>One time a game was played, from start to quit. Only time with the game in front counts.</summary>
public sealed class GameSession
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Stays the same for one game between sessions.</summary>
    public string GameKey { get; set; } = "";
    public string Game { get; set; } = "";

    /// <summary>What the person changed, in their words.</summary>
    public string Label { get; set; } = "";
    public DateTime Started { get; set; }
    public double PlayedSeconds { get; set; }

    /// <summary>The app or the PC stopped before the game did, so the end is missing.</summary>
    public bool Interrupted { get; set; }
    public SessionFps? Fps { get; set; }
    public FpsMissing FpsMissing { get; set; }
    public double? HottestGpu { get; set; }
    public double? HottestCpu { get; set; }
    public KeyFigures Averages { get; set; } = new();
    public Finding[] Findings { get; set; } = [];
}

/// <summary>
/// Adds up a session while it runs. Hours of play are millions of frames, so it counts them in narrow bins and
/// keeps none. Call it from one thread.
/// </summary>
public sealed class SessionRecorder(string gameKey, string game, DateTime started)
{
    /// <summary>Shorter than this is a launcher, a crash or a quick look, and its numbers mean nothing.</summary>
    public const double LeastSeconds = 120;

    /// <summary>A game slows down in the background on purpose, and takes a moment to come back.</summary>
    public const double SettleSeconds = 1;
    private const double PauseMs = 1000;
    private const double LeastFpsSeconds = 30;

    private readonly Guid _id = Guid.NewGuid();
    private readonly FrameBins _bins = new();
    private readonly StutterFinder _stutters = new();
    private readonly List<FpsPoint> _timeline = [];
    private readonly List<KeyFigures> _samples = [];
    private readonly Peak _gpu = new(), _cpu = new();
    private double _inFront;
    private double _pointMs, _pointFrom;
    private int _pointFrames, _pauses;

    public Guid Id => _id;
    public double PlayedSeconds { get; private set; }

    /// <summary>Set to drop the frame rate, for the reason given. The rest of the session goes on.</summary>
    public FpsMissing FpsMissing { get; set; } = FpsMissing.NoFrames;

    /// <param name="seconds">Since the last call.</param>
    public void Tick(double seconds, bool inFront)
    {
        if (!inFront) { _inFront = 0; return; }
        if (_inFront == 0) _stutters.Break();
        _inFront += seconds;
        PlayedSeconds += seconds;
    }

    public void AddFrames(IReadOnlyList<double> frameMs)
    {
        if (_inFront < SettleSeconds) return;
        foreach (var ms in frameMs)
        {
            if (ms <= 0) continue;
            if (ms >= PauseMs)
            {
                _pauses++;
                _stutters.Break();
                continue;
            }
            _bins.Add(ms);
            _stutters.Add(ms, PlayedSeconds);
            if (_pointFrames == 0) _pointFrom = PlayedSeconds;
            _pointFrames++;
            _pointMs += ms;
            if (_pointMs < PointMs) continue;
            _timeline.Add(new FpsPoint(Math.Round(_pointFrom, 1), Math.Round(_pointFrames * 1000 / _pointMs, 1)));
            (_pointFrames, _pointMs) = (0, 0);
        }
    }

    private const double PointMs = 10_000;

    public void AddSample(KeyFigures figures)
    {
        if (_inFront == 0) return;
        _samples.Add(figures);
        _gpu.Add(figures.GpuTemperature);
        _cpu.Add(figures.CpuTemperature);
    }

    /// <summary>Null when it was too short to say anything.</summary>
    public GameSession? Build(bool interrupted = false)
    {
        if (PlayedSeconds < LeastSeconds) return null;
        var hasFps = FpsMissing == FpsMissing.None && _bins.TotalMs >= LeastFpsSeconds * 1000;
        return new GameSession
        {
            Id = _id,
            GameKey = gameKey,
            Game = game,
            Started = started,
            PlayedSeconds = Math.Round(PlayedSeconds),
            Interrupted = interrupted,
            FpsMissing = hasFps ? FpsMissing.None : FpsMissing == FpsMissing.None ? FpsMissing.NoFrames : FpsMissing,
            Fps = !hasFps ? null : new SessionFps(
                _bins.TotalMs / 1000, _bins.Count * 1000 / _bins.TotalMs, _bins.Low(100), _bins.Low(1000),
                _stutters.Count, _pauses, _stutters.Worst(), [.. _timeline]),
            HottestGpu = _gpu.Value,
            HottestCpu = _cpu.Value,
            Averages = KeyFigures.Average(_samples),
            Findings = _samples.Count >= Diagnosis.MinimumSamples ? [.. Diagnosis.Of(_samples)] : [],
        };
    }

    /// <summary>The highest value that lasted. One wrong reading from a sensor must not look like an overheating PC.</summary>
    private sealed class Peak
    {
        private double? _before, _last;
        public double? Value { get; private set; }

        public void Add(double? reading)
        {
            if (reading is not { } now) return;
            if (_before is { } a && _last is { } b)
            {
                var middle = Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), now));
                Value = Value is { } highest ? Math.Max(highest, middle) : middle;
            }
            (_before, _last) = (_last, now);
        }
    }
}

/// <summary>Counts frame times in bins half a percent wide, which is far finer than the noise between two sessions.</summary>
public sealed class FrameBins
{
    private const double Least = 0.05;
    private static readonly double Width = Math.Log(1.005);

    private readonly long[] _counts = new long[(int)(Math.Log(1_000_000 / Least) / Math.Log(1.005)) + 1];
    private readonly double[] _sums;

    public FrameBins() => _sums = new double[_counts.Length];

    public long Count { get; private set; }
    public double TotalMs { get; private set; }

    public void Add(double ms)
    {
        var bin = Math.Clamp((int)(Math.Log(ms / Least) / Width), 0, _counts.Length - 1);
        _counts[bin]++;
        _sums[bin] += ms;
        Count++;
        TotalMs += ms;
    }

    /// <summary>The same as <see cref="FrameStats.Low"/>.</summary>
    public double Low(int oneIn)
    {
        if (Count == 0) return 0;
        var wanted = (Count + oneIn - 1) / oneIn;
        var left = wanted;
        double sum = 0;
        for (var bin = _counts.Length - 1; left > 0; bin--)
        {
            if (_counts[bin] == 0) continue;
            var take = Math.Min(left, _counts[bin]);
            sum += _sums[bin] * take / _counts[bin];
            left -= take;
        }
        return wanted * 1000 / sum;
    }
}

/// <summary>Finds frames that took far longer than the ones around them, so a heavy scene is not called stutter.</summary>
public sealed class StutterFinder
{
    private const int Around = 31;
    private const double Factor = 2.5;

    /// <summary>At 240 FPS a frame can take three times as long and still be too short to see.</summary>
    private const double NoticeableMs = 25;
    private const double SameSeconds = 1;
    private const int Keep = 5;

    private readonly Queue<(double Ms, double At)> _recent = new();
    private readonly List<Stutter> _worst = [];
    private Stutter? _open;
    private double _openUntil;

    public int Count { get; private set; }

    public void Add(double ms, double at)
    {
        _recent.Enqueue((ms, at));
        if (_recent.Count > Around) _recent.Dequeue();
        if (_recent.Count < Around) return;
        var middle = _recent.ElementAt(Around / 2);
        if (middle.Ms < NoticeableMs) return;
        var sorted = _recent.Select(r => r.Ms).Order().ToArray();
        if (middle.Ms > sorted[Around / 2] * Factor) Found(middle.Ms, middle.At);
    }

    /// <summary>The next frame does not follow the last one.</summary>
    public void Break() => _recent.Clear();

    public Stutter[] Worst() => [.. (_open is null ? _worst : _worst.Append(_open)).OrderByDescending(s => s.Ms).Take(Keep)];

    private void Found(double ms, double at)
    {
        if (_open is not null && at <= _openUntil)
        {
            if (ms > _open.Ms) _open = new Stutter(Math.Round(at, 1), Math.Round(ms, 1));
        }
        else
        {
            if (_open is not null) _worst.Add(_open);
            if (_worst.Count > Keep) _worst.Remove(_worst.MinBy(s => s.Ms)!);
            _open = new Stutter(Math.Round(at, 1), Math.Round(ms, 1));
            Count++;
        }
        _openUntil = at + SameSeconds;
    }
}

public static class SessionComparison
{
    /// <summary>People play different parts of a game each time, so sessions differ more than two runs of a benchmark.</summary>
    public const double NoisePercent = 5;
    public const double NoiseDegrees = 2;

    /// <summary>The session of the same game before this one, preferring one that has a frame rate when this one does.</summary>
    public static GameSession? Before(GameSession session, IEnumerable<GameSession> all)
    {
        var earlier = all.Where(s => s.Id != session.Id && s.GameKey == session.GameKey && s.Started < session.Started)
            .OrderByDescending(s => s.Started).ToArray();
        return (session.Fps is null ? null : earlier.FirstOrDefault(s => s.Fps is not null)) ?? earlier.FirstOrDefault();
    }

    public static IReadOnlyList<ComparisonRow> Of(IReadOnlyList<GameSession> sessions)
    {
        ComparisonRow[] rows =
        [
            Percent("Average FPS", "0.0", true, s => s.Fps?.AverageFps),
            Percent("1% low FPS", "0.0", true, s => s.Fps?.Low1Fps),
            Percent("0.1% low FPS", "0.0", true, s => s.Fps?.Low01Fps),
            // These two swing wildly between sessions. A percentage would make luck look like a result.
            Plain("Stutters an hour", "0", s => s.Fps?.StuttersPerHour),
            Plain("Worst stutter", "0 ms", s => s.Fps is { } fps ? fps.Worst.FirstOrDefault()?.Ms ?? 0 : null),
            Degrees("Hottest graphics", s => s.HottestGpu),
            Degrees("Hottest processor", s => s.HottestCpu),
        ];
        return [.. rows.Where(r => r.Values.Any(v => v is not null))];

        ComparisonRow Percent(string name, string format, bool higherIsBetter, Func<GameSession, double?> pick) =>
            ComparisonRow.Percent(name, format, higherIsBetter, [.. sessions.Select(pick)], NoisePercent);

        ComparisonRow Plain(string name, string format, Func<GameSession, double?> pick) =>
            new(name, format, false, [.. sessions.Select(pick)], new double?[sessions.Count]);

        ComparisonRow Degrees(string name, Func<GameSession, double?> pick)
        {
            double?[] values = [.. sessions.Select(pick)];
            return new(name, "0 °C", false, values, [.. values.Select((v, i) => i == 0 ? null : v - values[0])])
                { Noise = NoiseDegrees, InDegrees = true };
        }
    }

    /// <summary>One sentence for the card after a game. Null when there is nothing to compare with.</summary>
    public static string? Headline(GameSession session, GameSession? before)
    {
        if (before is null) return null;
        var rows = Of([before, session]);
        var parts = new List<string>();
        var sameFps = false;
        if (rows.FirstOrDefault(r => r.Name == "Average FPS") is { } fps && fps.Changes[1] is { } change)
            if (!(sameFps = fps.Meaning(1) == ChangeMeaning.Same)) parts.Add($"{Math.Abs(change):0}% {(change > 0 ? "more" : "less")} FPS");
        if (rows.FirstOrDefault(r => r.Name == "Hottest graphics") is { } heat && heat.Changes[1] is { } degrees && heat.Meaning(1) != ChangeMeaning.Same)
            parts.Add($"a graphics card {Math.Abs(degrees):0} °C {(degrees > 0 ? "hotter" : "cooler")}");
        if (parts.Count == 0) return sameFps ? "About the same FPS as last time." : null;
        var text = $"{string.Join(" and ", parts)} than last time.";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }
}

public static class SessionText
{
    public static string Length(double seconds)
    {
        var minutes = (int)Math.Round(seconds / 60);
        return minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
    }

    public static string? WhyNoFps(FpsMissing missing) => missing switch
    {
        FpsMissing.None => null,
        FpsMissing.NoPermission => "FPS wasn't recorded, because Windows only shares it with administrator permission.",
        FpsMissing.AntiCheat => "FPS wasn't recorded, because an anti-cheat was running.",
        FpsMissing.Refused => "FPS wasn't recorded, because Windows refused to share it.",
        _ => "FPS wasn't recorded, because Windows reported too few frames from this game.",
    };

    /// <summary>What a person should know before trusting the numbers.</summary>
    public static IReadOnlyList<string> Notes(GameSession session)
    {
        var notes = new List<string>();
        if (session.Interrupted) notes.Add("Essentials or the PC stopped before the game did, so up to a minute at the end is missing.");
        if (WhyNoFps(session.FpsMissing) is { } why) notes.Add(why);
        if (session.Fps is not { } fps) return notes;
        if (fps.Seconds < session.PlayedSeconds * 0.8) notes.Add($"The FPS covers {Length(fps.Seconds)} of the {Length(session.PlayedSeconds)} you played.");
        if (fps.Pauses > 0) notes.Add($"The game stopped drawing for over a second {(fps.Pauses == 1 ? "once" : $"{fps.Pauses} times")}. That is usually loading, so it is left out.");
        if (fps.Worst.Length > 0)
            notes.Add($"Worst stutters: {string.Join(", ", fps.Worst.Select(s => $"{s.Ms:0} ms at {Clock(s.AtSeconds)}"))}. Ones during loading screens don't matter.");
        return notes;
    }

    private static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time.Minutes}:{time.Seconds:00}";
    }
}

public sealed class SessionStore(string folder) : RecordStore<GameSession>(folder, s => s.Id, s => s.Started);
