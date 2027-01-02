using System.Windows.Threading;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.GameOverlay;

/// <summary>Decides when the overlay window shows and what is on it.</summary>
public sealed class OverlayController
{
    private readonly OverlaySettings _usual;
    private OverlaySettings? _look;
    private bool _wasOn, _quiet;
    private readonly TelemetryService _telemetry = TelemetryService.Shared;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private OverlayWindow? _window;
    private IDisposable? _sensors, _frames;
    private ForegroundApp? _last;
    private int? _desktop;

    public OverlayController(OverlaySettings settings)
    {
        _usual = settings;
        _timer.Tick += (_, _) => Tick();
        _telemetry.Changed += () => { if (IsOn) Changed?.Invoke(); };
    }

    private OverlaySettings Active => _look ?? _usual;

    public bool IsOn { get; private set; }

    /// <summary>The game whose profile is in charge, or null.</summary>
    public string? Game { get; private set; }

    /// <summary>A game profile needs the frame rate, but asking for permission would put a question on top of the game.</summary>
    public bool HoldsBackFrames => IsOn && Active.NeedsFrames && _frames is null;

    /// <summary>The overlay is on but hidden because of this anti-cheat.</summary>
    public AntiCheatInfo? HiddenFor => IsOn && !_usual.AllowWithAntiCheat ? _telemetry.GameAntiCheat : null;

    public event Action? Changed;

    public void Toggle()
    {
        if (IsOn) TurnOff();
        else
        {
            _quiet = false; // the person asked for it, so Windows may ask too
            TurnOn();
        }
    }

    public void TurnOn()
    {
        if (IsOn) return;
        IsOn = true;
        _sensors = _telemetry.UseSensors();
        ApplySettings();
        _timer.Start();
        Changed?.Invoke();
    }

    public void TurnOff()
    {
        if (!IsOn) return;
        IsOn = false;
        _timer.Stop();
        _window?.Close();
        _window = null;
        _frames?.Dispose();
        _sensors?.Dispose();
        (_frames, _sensors) = (null, null);
        Changed?.Invoke();
    }

    /// <summary>A game's profile takes over until <see cref="EndGame"/>. Nothing of it is saved.</summary>
    public void BeginGame(string game, bool on, OverlaySettings? look)
    {
        if (Game is null) _wasOn = IsOn;
        (Game, _look, _quiet) = (game, look, true);
        Switch(on);
    }

    public void EndGame()
    {
        if (Game is null) return;
        (Game, _look) = (null, null);
        Switch(_wasOn);
        _quiet = false;
    }

    private void Switch(bool on)
    {
        if (on && IsOn) ApplySettings();
        else if (on) TurnOn();
        else TurnOff();
        Changed?.Invoke();
    }

    /// <summary>Asks for the frame rate again after it was refused or the helper stopped.</summary>
    public void RetryFrames()
    {
        _quiet = false;
        _frames?.Dispose();
        _frames = null;
        ApplySettings();
    }

    public void ApplySettings()
    {
        if (!IsOn) return;
        _timer.Interval = TimeSpan.FromSeconds(1.0 / Math.Clamp(Active.UpdatesPerSecond, 1, 10));
        if (Active.NeedsFrames)
        {
            if (!_quiet || _telemetry.HelperIsRunning) _frames ??= _telemetry.UseFrames();
        }
        else
        {
            _frames?.Dispose();
            _frames = null;
        }
        Tick();
    }

    private void Tick()
    {
        // Permission may have come in the meantime, for another tool for example.
        if (HoldsBackFrames && _telemetry.HelperIsRunning) _frames = _telemetry.UseFrames();
        // Windows has no program in front for a moment while the person switches. Stay where we were.
        var app = ForegroundApp.Get() ?? _last;
        _last = app;
        var show = app is not null && _telemetry.AntiCheatChecked
            && OverlayContent.ShouldShow(Active.Shows, app.FillsScreen, _telemetry.GameAntiCheat is not null, _usual.AllowWithAntiCheat);
        if (!show)
        {
            // Closed, not just hidden: while an anti-cheat runs there should be no overlay window at all.
            _window?.Close();
            _window = null;
            return;
        }
        var frames = FindFrames(app!);
        _window ??= new OverlayWindow();
        _window.Panel.Show(Active, OverlayContent.Build(Active.Items, frames, _telemetry.Figures, Active.WarnAt), frames?.Recent ?? []);
        _window.Place(app!.FillsScreen ? app.Monitor : app.WorkArea, Active.Corner); // beside the taskbar, not on it
    }

    private LiveFrames? FindFrames(ForegroundApp app)
    {
        var own = _telemetry.Frames.Live(app.ProcessId);
        if (own is not null || app.FillsScreen) return own;
        if (_desktop is null || _telemetry.Frames.Live(_desktop.Value) is not { } desktop)
        {
            _desktop = ForegroundApp.DesktopProcessId(); // it gets a new id when Windows restarts it
            desktop = _desktop is { } id ? _telemetry.Frames.Live(id) : null;
        }
        return OverlayContent.PickFrames(own, app.FillsScreen, desktop);
    }
}
