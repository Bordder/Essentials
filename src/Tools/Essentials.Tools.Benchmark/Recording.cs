using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Essentials.Core;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.Benchmark;

public enum RecordingStep { Idle, WaitingForGame, Countdown, Recording }

/// <summary>Takes one run from the start button or shortcut to a saved result. It works with the page closed.</summary>
public sealed class Recording
{
    private readonly BenchmarkSettings _settings;
    private readonly Action<BenchmarkRun> _keep;
    private readonly TelemetryService _telemetry = TelemetryService.Shared;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch _clock = new();
    private readonly List<KeyFigures> _samples = [];
    private RunRecorder? _recorder;
    private IDisposable? _frames, _sensors, _listener;
    private string _game = "";
    private DateTime _started;

    public Recording(BenchmarkSettings settings, Action<BenchmarkRun> keep)
    {
        (_settings, _keep) = (settings, keep);
        _timer.Tick += (_, _) => Tick();
    }

    private IDisposable? _work;

    public RecordingStep Step { get; private set; }

    /// <summary>What is happening, or how the last recording ended.</summary>
    public string Message { get; private set; } = "";

    public event Action? Changed;
    public event Action<BenchmarkRun>? Finished;

    public void Toggle()
    {
        if (Step == RecordingStep.Idle) Begin();
        else if (Step == RecordingStep.Recording) _recorder!.Stop();
        else Cancel();
    }

    public void Cancel()
    {
        if (Step == RecordingStep.Idle) return;
        End("Cancelled.");
    }

    private void Begin()
    {
        _recorder = null;
        _samples.Clear();
        _frames = _telemetry.UseFrames();
        _sensors = _telemetry.UseSensors();
        _telemetry.Updated += Sample;
        _timer.Start();
        Show(RecordingStep.WaitingForGame, "Starting. Windows may ask for permission to read frame times.");
    }

    private void Tick()
    {
        if (_telemetry.FrameState == FeatureState.Failed) { End(_telemetry.FrameProblem ?? "Frame times are not available."); return; }

        if (_recorder is null)
        {
            if (_telemetry.FrameState != FeatureState.On) return;
            var app = ForegroundApp.Get();
            if (app is null || app.IsEssentials || _telemetry.Frames.Live(app.ProcessId) is null)
            {
                Show(RecordingStep.WaitingForGame, "Switch to your game. Recording starts there.");
                return;
            }
            _game = app.Name();
            _recorder = new RunRecorder(_settings.DelaySeconds, _settings.LengthSeconds);
            _listener = _telemetry.Frames.Listen(app.ProcessId, _recorder.AddFrames);
            _clock.Restart();
        }

        var before = _recorder.State;
        var state = _recorder.Tick(_clock.Elapsed.TotalSeconds);
        if (before == RecorderState.Waiting && state == RecorderState.Recording)
        {
            _started = DateTime.Now;
            _samples.Clear();
            Sound(880);
        }
        switch (state)
        {
            case RecorderState.Waiting:
                Show(RecordingStep.Countdown, $"{_game} starts in {Math.Ceiling(_settings.DelaySeconds - _clock.Elapsed.TotalSeconds):0}");
                break;
            case RecorderState.Recording:
                var length = _settings.LengthSeconds > 0 ? $" of {_settings.LengthSeconds}" : "";
                Show(RecordingStep.Recording, $"Recording {_game}: {_recorder.RecordedSeconds:0}{length} s");
                break;
            default:
                Finish(_recorder);
                break;
        }
    }

    private void Finish(RunRecorder recorder)
    {
        if (recorder.Frames.Count < 2) { End("Nothing was recorded, because the game stopped drawing."); return; }
        var run = new BenchmarkRun
        {
            Game = _game,
            Label = _settings.Label.Trim(),
            Started = _started,
            FrameMs = [.. recorder.Frames.Select(ms => Math.Round(ms, 4))],
            Hardware = KeyFigures.Average(_samples),
            Findings = _samples.Count >= Diagnosis.MinimumSamples ? [.. Diagnosis.Of(_samples)] : [],
        };
        Sound(660);
        try { _keep(run); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            End($"The run could not be saved: {error.Message}");
            return;
        }
        End("Run saved.");
        Finished?.Invoke(run);
    }

    private void Sample() => _samples.Add(_telemetry.Figures);

    private void End(string message)
    {
        _timer.Stop();
        _telemetry.Updated -= Sample;
        _listener?.Dispose();
        _frames?.Dispose();
        _sensors?.Dispose();
        (_listener, _frames, _sensors, _recorder) = (null, null, null, null);
        Show(RecordingStep.Idle, message);
    }

    private void Show(RecordingStep step, string message)
    {
        if (step == Step && message == Message) return;
        (Step, Message) = (step, message);
        if (step == RecordingStep.Idle) { _work?.Dispose(); _work = null; }
        else _work ??= Work.Begin("Benchmark is recording a game");
        Changed?.Invoke();
    }

    private void Sound(int pitch)
    {
        if (_settings.Sounds) _ = Task.Run(() => Console.Beep(pitch, 180));
    }
}
