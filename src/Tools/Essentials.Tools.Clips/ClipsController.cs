using System.Windows.Threading;
using Essentials.Core;
using Essentials.Tools.Clips.Engine;
using Essentials.Tools.Clips.Views;
using Essentials.Tools.Clips.Windows;

namespace Essentials.Tools.Clips;

/// <summary>
/// Owns the recorder and lives as long as the app, so recording goes on while the page is
/// closed. Everything here runs on the UI thread.
/// </summary>
public sealed class ClipsController : IDisposable
{
    private readonly IToolContext _context;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Notice _notice = new();
    private IDisposable? _recordKey, _replayKey;
    private Recorder? _recorder;
    private SoundInput? _computerInput;
    private DateTime _recordingSince;
    private IDisposable? _recordingWork;
    private bool _busy;
    private int _retries;
    private bool _retrying, _closed;
    private int? _gameSeconds;
    private bool _gameReplay, _replayOffLater;

    public ClipsSettings Settings { get; }
    public CaptureTarget? Target { get; private set; }

    /// <summary>The clip being written now.</summary>
    public string? RecordingPath
    {
        get;
        private set
        {
            field = value;
            _recordingWork?.Dispose();
            _recordingWork = value is null ? null : Work.Begin("Clips is recording");
        }
    }
    public bool IsRecording => RecordingPath is not null;
    public bool IsReplayOn => _recorder is { HasReplay: true };
    /// <summary>Clipping is switched on but couldn't start or stopped by itself, and is tried again every so often.</summary>
    public bool IsReplayWaiting => (Settings.Replay || _gameReplay) && !IsReplayOn;
    /// <summary>The game whose profile is in charge, or null.</summary>
    public string? Game { get; private set; }
    /// <summary>How much a clip of the last seconds holds right now. A game's profile can change it for a while.</summary>
    public int ReplaySeconds => _gameSeconds ?? Settings.ReplaySeconds;
    public bool IsBusy => _busy;
    public TimeSpan RecordingFor => IsRecording ? DateTime.UtcNow - _recordingSince : TimeSpan.Zero;
    public string EncoderLabel => _recorder?.EncoderLabel ?? "";
    public float ComputerPeak => _recorder?.ComputerLane.Peak ?? 0;
    public float MicrophonePeak => _recorder?.MicrophoneLane.Peak ?? 0;
    public bool RecordsEverythingInstead => _computerInput?.FellBack == true;

    /// <summary>The last thing that went wrong, until something works again.</summary>
    public string? Problem { get; private set; }

    public string? RecordKeyProblem { get; private set; }
    public string? ReplayKeyProblem { get; private set; }

    /// <summary>Something the page shows has changed.</summary>
    public event Action? Changed;
    /// <summary>A new clip was saved here.</summary>
    public event Action<string>? ClipSaved;

    public ClipsController(IToolContext context)
    {
        _context = context;
        Settings = context.Settings.Load<ClipsSettings>().Cleaned();
        RegisterKeys();
        // Turning on capture takes a moment, and app start should not wait for it.
        if (Settings.Replay) _dispatcher.BeginInvoke(DispatcherPriority.Background, async () => await SetReplay(true));
    }

    public void Log(string message, Exception? error = null) => _context.Log(message, error);

    // ---- Settings ----

    public void Save()
    {
        try { _context.Settings.Save(Settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log("Could not save settings", error); }
    }

    public void RegisterKeys()
    {
        _recordKey?.Dispose();
        _replayKey?.Dispose();
        (_recordKey, RecordKeyProblem) = Register(Settings.RecordKey, async () => await ToggleRecording());
        (_replayKey, ReplayKeyProblem) = Register(Settings.ReplayKey, async () => await SaveReplay());
        Changed?.Invoke();
    }

    private (IDisposable?, string?) Register(string text, Action pressed)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, null);
        if (!Hotkey.TryParse(text, out var key)) return (null, $"\"{text}\" is not a shortcut. Use something like Ctrl+Alt+R.");
        var registered = _context.Hotkeys.TryRegister(key, pressed);
        return (registered, registered is null ? $"{key} is used by another app or tool. Choose another." : null);
    }

    public async Task SelectTarget(CaptureTarget target)
    {
        if (Target == target || IsRecording) return;
        Target = target;
        if (target.IsScreen)
        {
            Settings.Screen = Math.Max(0, CaptureTarget.Screens().FindIndex(screen => screen.Handle == target.Handle));
            Save();
        }
        await Restart();
    }

    /// <summary>Saves a changed capture setting. Clipping starts over with it.</summary>
    public async Task ApplyCaptureSettings()
    {
        Save();
        await Restart();
    }

    /// <summary>Volumes can change while clipping is on, without starting it over.</summary>
    public void ApplyVolumes()
    {
        Save();
        if (_recorder is null) return;
        _recorder.ComputerLane.Gain = Settings.ComputerVolume;
        _recorder.MicrophoneLane.Gain = Settings.MicrophoneVolume;
    }

    /// <summary>The clip length can change at any time. A longer one fills up from what is kept now.</summary>
    public void SetReplayLength(int seconds)
    {
        Settings.ReplaySeconds = seconds;
        Settings.Cleaned();
        _gameSeconds = null; // a choice by hand beats the game's profile
        ApplyLength();
        Save();
        Changed?.Invoke();
    }

    private void ApplyLength()
    {
        if (IsReplayOn) _recorder!.ReplaySeconds = ReplaySeconds;
    }

    // ---- Game profiles ----

    /// <summary>A game's profile takes over until <see cref="EndGame"/>. Nothing of it is saved.</summary>
    public void BeginGame(string game, int? seconds, bool turnOn)
    {
        Game = game;
        _gameSeconds = seconds is { } s ? new ClipsSettings { ReplaySeconds = s }.Cleaned().ReplaySeconds : null;
        ApplyLength();
        SetGameReplay(turnOn);
        Changed?.Invoke();
    }

    public void EndGame()
    {
        if (Game is null) return;
        Game = null;
        _gameSeconds = null;
        ApplyLength();
        SetGameReplay(false);
        Changed?.Invoke();
    }

    private async void SetGameReplay(bool on)
    {
        if (on == _gameReplay) return;
        // Clipping that the person turned on themselves is theirs, so the profile must not turn it off.
        if (on && (IsReplayOn || Settings.Replay)) return;
        _gameReplay = on;
        _replayOffLater = false;
        while (_busy) await Task.Delay(50);
        if (on != _gameReplay || _closed) return;
        if (on)
        {
            await TurnReplay(true, forGame: true);
            if (IsReplayWaiting) _ = KeepTrying();
        }
        else if (IsRecording) _replayOffLater = true;
        else if (!Settings.Replay) await TurnReplay(false, forGame: true);
    }

    private async Task Restart()
    {
        // A setting can change while the recorder is starting. Waiting means the last change always counts.
        while (_busy) await Task.Delay(50);
        if (IsRecording || !(IsReplayOn || IsReplayWaiting)) { Changed?.Invoke(); return; }
        await SetReplay(true, restart: true);
    }

    // ---- Recording ----

    private CaptureTarget CurrentTarget()
    {
        if (Target is { IsScreen: false } window)
        {
            if (window.StillExists) return window;
            // Never fall back to the whole screen: that would record more than was asked for.
            Target = null;
            throw new MediaException($"\"{window.Name}\" was closed. Choose what to record.");
        }
        var screens = CaptureTarget.Screens();
        if (screens.Count == 0) throw new MediaException("Windows reports no screen to record.");
        // The numbers of screens change when one is plugged in, so look the screen up each time.
        var screen = Target is { IsScreen: true } chosen ? screens.Find(s => s.Handle == chosen.Handle) : null;
        return screen ?? screens[Math.Clamp(Settings.Screen, 0, screens.Count - 1)];
    }

    private async Task OpenRecorder(bool replay, bool quiet = false)
    {
        await Task.Run(() => Ffmpeg.Load());
        var target = Target = CurrentTarget();
        var (width, height) = ClipMath.Scale(target.Width, target.Height, Settings.MaxHeight);
        var oneApp = Settings.Computer == ComputerSound.OnlyThisWindow && !target.IsScreen;
        _computerInput = Settings.Computer == ComputerSound.Off ? null
            : new SoundInput(oneApp ? SoundInputKind.OneApp : SoundInputKind.Everything, null, target.ProcessId, m => Log(m));
        Recorder? recorder = null;
        recorder = new Recorder(new RecorderOptions
        {
            Capture = Environment.GetEnvironmentVariable("ESSENTIALS_CLIPS_CAPTURE") ?? target.Chain(Settings.Fps, Settings.Cursor, Settings.MaxHeight),
            Video = new VideoSettings(width, height, Settings.Fps, ClipMath.BitRate(width, height, Settings.Fps, Settings.Quality, Settings.Codec)),
            Codec = Settings.Codec,
            Computer = _computerInput,
            Microphone = Settings.Microphone ? new SoundInput(SoundInputKind.Microphone, Settings.MicrophoneId, 0, m => Log(m)) : null,
            ComputerGain = Settings.ComputerVolume,
            MicrophoneGain = Settings.MicrophoneVolume,
            SeparateTracks = Settings.SeparateTracks,
            ReplaySeconds = replay ? ReplaySeconds : 0,
            ReplayFolder = Path.Combine(_context.DataFolder, "replay"),
            // While it keeps failing for the same reason, every try would fill the log with the same lines.
            Log = m => { if (!quiet || _recorder == recorder) Log(m); },
        });
        recorder.Ended += error => _dispatcher.BeginInvoke(async () => await OnEnded(recorder, error));
        try { await recorder.Start(); }
        catch
        {
            await Task.Run(recorder.Dispose);
            throw;
        }
        _recorder = recorder;
    }

    private async Task CloseRecorder()
    {
        var recorder = _recorder;
        _recorder = null;
        _computerInput = null;
        _replayOffLater = false;
        if (recorder is not null) await Task.Run(recorder.Dispose);
    }

    /// <summary>Runs one action at a time, so a double press can't start two recorders.</summary>
    private async Task Exclusive(Func<Task> action, bool quiet = false)
    {
        if (_busy) return;
        _busy = true;
        using var busy = Work.Begin("Clips is busy");
        Changed?.Invoke();
        try { await action(); }
        catch (Exception error)
        {
            var problem = error is MediaException ? error.Message : $"Something went wrong: {error.Message}";
            var isNews = problem != Problem;
            Problem = problem;
            // Trying again must not repeat itself on top of a game.
            if (quiet && !isNews) return;
            Log("Clips", error);
            if (!quiet) ShowNotice(problem, true);
        }
        finally
        {
            _busy = false;
            Changed?.Invoke();
        }
    }

    public Task ToggleRecording() => Exclusive(IsRecording ? StopRecording : StartRecording);

    private async Task StartRecording()
    {
        Problem = null;
        Directory.CreateDirectory(Settings.Folder);
        CheckSpace();
        if (_recorder is null) await OpenRecorder(replay: false);
        RecordingPath = ClipMath.NewPath(Settings.Folder, ClipName(), DateTime.Now);
        _recordingSince = DateTime.UtcNow;
        _recorder!.BeginRecording(RecordingPath);
        ShowNotice("Recording started");
    }

    private async Task StopRecording()
    {
        var path = RecordingPath!;
        var length = RecordingFor;
        RecordingPath = null;
        try
        {
            await _recorder!.EndRecording();
        }
        finally
        {
            if (!IsReplayOn || _replayOffLater) await CloseRecorder();
        }
        ShowNotice($"Clip saved, {ClipMath.Clock(length.TotalSeconds)}");
        ClipSaved?.Invoke(path);
    }

    public async Task SetReplay(bool on, bool restart = false)
    {
        // Switched by hand, so from here on it is the person's own choice and not the profile's.
        if (!restart) _gameReplay = false;
        await TurnReplay(on, restart);
        if (IsReplayWaiting) _ = KeepTrying();
    }

    private Task TurnReplay(bool on, bool restart = false, bool quiet = false, bool forGame = false) => Exclusive(async () =>
    {
        if (IsRecording) return;
        // It comes back by itself at the next start only for a screen, because a window will be gone by then.
        var remember = on && Target is not { IsScreen: false };
        if (!forGame && !_gameReplay && remember != Settings.Replay) { Settings.Replay = remember; Save(); }
        if (on == IsReplayOn && !restart) return;
        if (!on) { await CloseRecorder(); return; }
        if (!quiet) Problem = null;
        await CloseRecorder();
        await OpenRecorder(replay: true, quiet);
        Problem = null;
    }, quiet);

    /// <summary>
    /// A screen that is switched off or asleep can't be captured, and a graphics driver takes a while to restart.
    /// Clipping comes back by itself however long that lasts, with longer waits when it keeps failing.
    /// </summary>
    private async Task KeepTrying()
    {
        if (_retrying) return;
        _retrying = true;
        try
        {
            while (IsReplayWaiting && !_closed)
            {
                Changed?.Invoke();
                await Task.Delay(ClipMath.RetryWait(++_retries));
                if (_busy || _closed || IsRecording || !IsReplayWaiting) continue;
                await TurnReplay(true, quiet: true);
                if (IsReplayOn) ShowNotice("Clipping is on again");
            }
        }
        finally { _retrying = false; }
        // Something that fails again right after starting keeps its longer waits.
        var recorder = _recorder;
        await Task.Delay(TimeSpan.FromMinutes(1));
        if (recorder is not null && recorder == _recorder) _retries = 0;
    }

    public Task SaveReplay() => Exclusive(async () =>
    {
        // Not an error of its own, because the page already shows the reason and must keep showing it.
        if (IsReplayWaiting) { ShowNotice("Clipping isn't running right now. It keeps trying by itself. Clips shows the reason.", true); return; }
        if (!IsReplayOn) throw new MediaException("Clipping is off, so there is nothing to save yet. Turn on \"Clip the last few seconds\" in Clips first.");
        Problem = null;
        Directory.CreateDirectory(Settings.Folder);
        CheckSpace();
        var path = ClipMath.NewPath(Settings.Folder, ClipName(), DateTime.Now);
        var seconds = await _recorder!.SaveReplay(path, ReplaySeconds);
        ShowNotice($"Saved the last {ClipMath.Clock(seconds)}");
        ClipSaved?.Invoke(path);
    });

    private string ClipName()
    {
        if (Target is { IsScreen: false } window) return CaptureTarget.FriendlyName(window.Name, window.App);
        return CaptureTarget.ForegroundName() is { Length: > 0 } name ? name : "Screen";
    }

    private void CheckSpace()
    {
        try
        {
            var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Settings.Folder))!).AvailableFreeSpace;
            if (free < 500_000_000) throw new MediaException($"Only {ClipMath.Bytes(free)} is free on the drive for your clips. Make some room first.");
        }
        catch (ArgumentException) { } // A network folder has no drive letter to ask about.
    }

    /// <summary>The window was closed, the graphics driver restarted, or the disk is full.</summary>
    private async Task OnEnded(Recorder recorder, Exception? error)
    {
        if (recorder != _recorder) return;
        while (_busy) await Task.Delay(50);
        if (recorder != _recorder) return;
        await Exclusive(async () =>
        {
            var path = RecordingPath;
            RecordingPath = null;
            try
            {
                if (path is not null)
                {
                    await recorder.EndRecording();
                    ShowNotice("The recording ended by itself and was saved");
                    ClipSaved?.Invoke(path);
                }
            }
            finally
            {
                await CloseRecorder();
            }
            if (error is not null) throw error;
            if (Target is { IsScreen: false } window && path is null) throw new MediaException($"Clipping stopped because \"{window.Name}\" was closed.");
        });
        if (IsReplayWaiting) _ = KeepTrying();
    }

    private void ShowNotice(string text, bool isProblem = false)
    {
        if (Settings.ShowNotices || isProblem) _notice.Show(text, isProblem);
    }

    public void Dispose()
    {
        _closed = true;
        _recordKey?.Dispose();
        _replayKey?.Dispose();
        _notice.Close();
        if (_recorder is not { } recorder) return;
        _recorder = null;
        // Closing the app must not lose the clip being recorded.
        try { if (IsRecording) Task.Run(recorder.EndRecording).Wait(TimeSpan.FromSeconds(20)); }
        catch (AggregateException error) { Log("The recording could not be finished", error.InnerException); }
        recorder.Dispose();
    }
}
