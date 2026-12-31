using System.Windows.Threading;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.GameOverlay;

/// <summary>Decides when the overlay window shows and what is on it.</summary>
public sealed class OverlayController
{
    private readonly OverlaySettings _settings;
    private readonly TelemetryService _telemetry = TelemetryService.Shared;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private OverlayWindow? _window;
    private IDisposable? _sensors, _frames;
    private ForegroundApp? _last;
    private (int Id, string Name) _named;
    private int? _desktop;

    public OverlayController(OverlaySettings settings)
    {
        _settings = settings;
        _timer.Tick += (_, _) => Tick();
        _telemetry.Changed += () => { if (IsOn) Changed?.Invoke(); };
    }

    public bool IsOn { get; private set; }

    /// <summary>The overlay is on but hidden because of this anti-cheat.</summary>
    public AntiCheatInfo? HiddenFor => IsOn && !_settings.AllowWithAntiCheat ? _telemetry.GameAntiCheat : null;

    public event Action? Changed;

    public void Toggle()
    {
        if (IsOn) TurnOff();
        else TurnOn();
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

    /// <summary>Asks for the frame rate again after it was refused or the helper stopped.</summary>
    public void RetryFrames()
    {
        _frames?.Dispose();
        _frames = null;
        ApplySettings();
    }

    public void ApplySettings()
    {
        if (!IsOn) return;
        _timer.Interval = TimeSpan.FromSeconds(1.0 / Math.Clamp(_settings.UpdatesPerSecond, 1, 10));
        if (_settings.NeedsFrames) _frames ??= _telemetry.UseFrames();
        else
        {
            _frames?.Dispose();
            _frames = null;
        }
        Tick();
    }

    private void Tick()
    {
        // Windows has no program in front for a moment while the person switches. Stay where we were.
        var app = ForegroundApp.Get() ?? _last;
        _last = app;
        var show = app is not null && _telemetry.AntiCheatChecked
            && OverlayContent.ShouldShow(_settings.Shows, app.FillsScreen, _telemetry.GameAntiCheat is not null, _settings.AllowWithAntiCheat);
        if (!show)
        {
            // Closed, not just hidden: while an anti-cheat runs there should be no overlay window at all.
            _window?.Close();
            _window = null;
            return;
        }
        var source = FindSource(app!);
        _window ??= new OverlayWindow();
        _window.Panel.Show(_settings, OverlayContent.Build(_settings.Items, source.Frames, _telemetry.Figures, _settings.WarnAt, source: source.Label), source.Frames?.Recent ?? []);
        _window.Place(app!.FillsScreen ? app.Monitor : app.WorkArea, _settings.Corner); // beside the taskbar, not on it
    }

    private FrameSource FindSource(ForegroundApp app)
    {
        if (_named.Id != app.ProcessId) _named = (app.ProcessId, app.IsEssentials ? "Essentials" : app.Name());
        var own = _telemetry.Frames.Live(app.ProcessId);
        LiveFrames? desktop = null;
        if (own is null && !app.FillsScreen)
        {
            if (_desktop is null || (desktop = _telemetry.Frames.Live(_desktop.Value)) is null)
            {
                _desktop = ForegroundApp.DesktopProcessId(); // it gets a new id when Windows restarts it
                if (_desktop is { } id) desktop = _telemetry.Frames.Live(id);
            }
        }
        return FrameSource.Pick(own, _named.Name, app.FillsScreen, desktop);
    }
}
