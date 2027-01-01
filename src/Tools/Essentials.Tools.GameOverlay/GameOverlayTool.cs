using Essentials.Core;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.GameOverlay;

public enum OverlayCorner { TopLeft, TopRight, BottomLeft, BottomRight }

public enum OverlayShape { List, Bar }

public sealed class OverlaySettings
{
    public List<OverlayItem> Items { get; set; } =
    [
        OverlayItem.Fps, OverlayItem.Low1, OverlayItem.Graph, OverlayItem.GpuLoad, OverlayItem.GpuTemperature,
        OverlayItem.CpuLoad, OverlayItem.CpuTemperature, OverlayItem.Memory,
    ];

    /// <summary>Always, as the owner asked. An older version saved "When", which is ignored so that it cannot bring back games only.</summary>
    public OverlayWhen Shows { get; set; } = OverlayWhen.Always;

    /// <summary>Off, because Windows then asks for permission every time Essentials starts.</summary>
    public bool OnAtStart { get; set; }
    public OverlayCorner Corner { get; set; } = OverlayCorner.TopLeft;
    public OverlayShape Shape { get; set; } = OverlayShape.List;
    /// <summary>The short names, such as FPS and GPU, in front of the numbers.</summary>
    public bool ShowLabels { get; set; } = true;
    public double Size { get; set; } = 100;
    public double Background { get; set; } = 65;
    public int UpdatesPerSecond { get; set; } = 2;
    public double WarnAt { get; set; } = 85;
    public string LabelColour { get; set; } = "#F5C518";
    public string Shortcut { get; set; } = "Ctrl+Alt+O";

    /// <summary>Off until the person decides, because no anti-cheat promises to accept overlays.</summary>
    public bool AllowWithAntiCheat { get; set; }

    public bool NeedsFrames => Items.Any(i => i is OverlayItem.Fps or OverlayItem.Low1 or OverlayItem.FrameTime or OverlayItem.Graph);
}

public sealed class GameOverlayTool : ITool
{
    private IToolContext _context = null!;
    private IDisposable? _shortcut;

    public string Id => "game-overlay";

    public OverlaySettings Settings { get; private set; } = new();
    public OverlayController Controller { get; private set; } = null!;

    public void Start(IToolContext context)
    {
        _context = context;
        TelemetryService.Shared.Log = context.Log;
        Settings = context.Settings.Load<OverlaySettings>();
        Controller = new OverlayController(Settings);
        SetShortcut(Settings.Shortcut);
        if (Settings.OnAtStart) Controller.TurnOn();
    }

    public object CreateView() => new GameOverlayView(this);

    public void Stop() => Controller.TurnOff();

    public void Save() => _context.Settings.Save(Settings);

    /// <summary>False when another program has the shortcut. The old one then stays.</summary>
    public bool SetShortcut(string text)
    {
        if (text.Length > 0 && _shortcut is not null && text == Settings.Shortcut) return true;
        IDisposable? registered = null;
        if (text.Length > 0 && (!Hotkey.TryParse(text, out var key) || (registered = _context.Hotkeys.TryRegister(key, Controller.Toggle)) is null)) return false;
        _shortcut?.Dispose();
        _shortcut = registered;
        Settings.Shortcut = text;
        return true;
    }
}
