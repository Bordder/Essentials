using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Essentials.Games;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.Benchmark;

/// <summary>
/// Watches every game from start to quit and hands over what it saw. It never makes Windows ask for permission by
/// itself, because that question would throw the person out of a fullscreen game.
/// </summary>
public sealed class SessionTracker
{
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(1);

    private readonly BenchmarkSettings _settings;
    private readonly Action<GameSession> _save;
    private readonly TelemetryService _telemetry = TelemetryService.Shared;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch _clock = new();
    private readonly Dictionary<int, Playing> _playing = [];
    private IDisposable? _watch, _sensors, _frames;

    /// <param name="save">Called every minute during a game, so a crash loses little, and once at the end.</param>
    public SessionTracker(BenchmarkSettings settings, Action<GameSession> save)
    {
        (_settings, _save) = (settings, save);
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>The games being recorded now.</summary>
    public IReadOnlyCollection<string> Now => [.. _playing.Values.Select(p => p.Game.Name)];

    /// <summary>A game quit and its session was long enough to keep.</summary>
    public event Action<GameSession>? Finished;
    public event Action? Changed;

    public void Apply()
    {
        if (_settings.AfterGames) _watch ??= GameWatcher.Shared.Watch(OnStarted, OnQuit);
        else Stop();
    }

    /// <summary>Ends every session and saves it. The app is closing or the person switched this off.</summary>
    public void Stop()
    {
        _watch?.Dispose();
        _watch = null;
        foreach (var playing in _playing.Values.ToArray()) End(playing);
    }

    private void OnStarted(RunningGame game)
    {
        if (_playing.ContainsKey(game.ProcessId)) return;
        _playing[game.ProcessId] = new Playing(game, new SessionRecorder(game.Key, game.Name, DateTime.Now)
        {
            FpsMissing = _telemetry.HelperIsRunning ? FpsMissing.NoFrames : FpsMissing.NoPermission,
        });
        if (_playing.Count == 1)
        {
            _sensors = _telemetry.UseSensors();
            _telemetry.Updated += Sample;
            _clock.Restart();
            _timer.Start();
        }
        Changed?.Invoke();
    }

    private void OnQuit(RunningGame game)
    {
        if (!_playing.TryGetValue(game.ProcessId, out var playing)) return;
        if (End(playing) is { } session) Finished?.Invoke(session);
    }

    private GameSession? End(Playing playing)
    {
        _playing.Remove(playing.Game.ProcessId);
        playing.Listener?.Dispose();
        ReleaseFrames();
        if (_playing.Count == 0)
        {
            _timer.Stop();
            _telemetry.Updated -= Sample;
            _sensors?.Dispose();
            _sensors = null;
        }
        var session = playing.Recorder.Build();
        if (session is not null) _save(session);
        Changed?.Invoke();
        return session;
    }

    private void Tick()
    {
        // The PC may have slept in between, and nobody plays then.
        var passed = Math.Min(_clock.Elapsed.TotalSeconds, 1);
        _clock.Restart();
        var front = ForegroundApp.Get()?.ProcessId;
        foreach (var playing in _playing.Values.ToArray())
        {
            playing.Recorder.Tick(passed, front == playing.Game.ProcessId);
            WatchFrames(playing);
            if (playing.SinceSaved.Elapsed < SaveEvery) continue;
            playing.SinceSaved.Restart();
            if (playing.Recorder.Build(interrupted: true) is { } sofar) _save(sofar);
        }
    }

    private void WatchFrames(Playing playing)
    {
        if (playing.Recorder.FpsMissing == FpsMissing.AntiCheat || !_telemetry.AntiCheatChecked) return;
        if (_telemetry.GameAntiCheat is not null && !_settings.FpsWithAntiCheat)
        {
            playing.Recorder.FpsMissing = FpsMissing.AntiCheat;
            playing.Listener?.Dispose();
            playing.Listener = null;
            ReleaseFrames();
            return;
        }
        if (playing.Listener is null)
        {
            if (!_telemetry.HelperIsRunning) return;
            _frames ??= _telemetry.UseFrames();
            playing.Listener = _telemetry.Frames.Listen(playing.Game.ProcessId, playing.Recorder.AddFrames);
        }
        // What it heard before a failure still counts.
        if (_telemetry.FrameState == FeatureState.On) playing.Recorder.FpsMissing = FpsMissing.None;
        else if (_telemetry.FrameState == FeatureState.Failed && playing.Recorder.FpsMissing != FpsMissing.None) playing.Recorder.FpsMissing = FpsMissing.Refused;
    }

    private void ReleaseFrames()
    {
        if (_playing.Values.Any(p => p.Listener is not null)) return;
        _frames?.Dispose();
        _frames = null;
    }

    private void Sample()
    {
        foreach (var playing in _playing.Values) playing.Recorder.AddSample(_telemetry.Figures);
    }

    private sealed class Playing(RunningGame game, SessionRecorder recorder)
    {
        public RunningGame Game => game;
        public SessionRecorder Recorder => recorder;
        public Stopwatch SinceSaved { get; } = Stopwatch.StartNew();
        public IDisposable? Listener { get; set; }
    }
}

/// <summary>Gets the yes from Windows while no game runs. It then lasts until Essentials closes.</summary>
public sealed class FramePermission
{
    private readonly TelemetryService _telemetry = TelemetryService.Shared;
    private IDisposable? _use;

    public bool IsAsking => _use is not null;
    public string? Problem { get; private set; }
    public event Action? Changed;

    public void Ask()
    {
        if (_use is not null || _telemetry.HelperIsRunning) return;
        Problem = null;
        _use = _telemetry.UseFrames();
        _telemetry.Changed += Look;
        Changed?.Invoke();
        Look(); // it may have failed already
    }

    private void Look()
    {
        if (_use is null || _telemetry.FrameState == FeatureState.Starting) return;
        _telemetry.Changed -= Look;
        Problem = _telemetry.FrameState == FeatureState.Failed ? _telemetry.FrameProblem : null;
        var use = _use;
        _use = null;
        use.Dispose();
        Changed?.Invoke();
    }
}
