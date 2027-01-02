using System.Text.Json;
using System.Text.Json.Serialization;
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

public sealed class GameOverlayTool : ITool, IOverlayForGames
{
    private static readonly JsonSerializerOptions LookFormat = new() { Converters = { new JsonStringEnumConverter() } };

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

    // ---- For game profiles ----

    public string Look => JsonSerializer.Serialize(Settings, LookFormat);

    public string? Describe(string look)
    {
        if (ReadLook(look) is not { } saved) return null;
        var corner = saved.Corner switch { OverlayCorner.TopLeft => "top left", OverlayCorner.TopRight => "top right", OverlayCorner.BottomLeft => "bottom left", _ => "bottom right" };
        return $"{saved.Items.Count} {(saved.Items.Count == 1 ? "item" : "items")} as a {(saved.Shape == OverlayShape.Bar ? "bar" : "list")}, {corner}, size {saved.Size:0}%";
    }

    public bool NeedsPermission(string? look) =>
        (look is null ? Settings : ReadLook(look) ?? Settings).NeedsFrames && !TelemetryService.Shared.HelperIsRunning;

    public void AskPermission()
    {
        var telemetry = TelemetryService.Shared;
        if (telemetry.HelperIsRunning || telemetry.FrameState == FeatureState.Starting) return;
        var use = telemetry.UseFrames();
        telemetry.Changed += Check;
        Check();

        // The helper stays after this, and then the frame rate starts without a question.
        void Check()
        {
            if (telemetry.FrameState == FeatureState.Starting) return;
            telemetry.Changed -= Check;
            use.Dispose();
        }
    }

    public void Begin(string game, bool on, string? look) => Controller.BeginGame(game, on, look is null ? null : ReadLook(look));

    public void End() => Controller.EndGame();

    private static OverlaySettings? ReadLook(string look)
    {
        try { return JsonSerializer.Deserialize<OverlaySettings>(look, LookFormat) is { Items: not null } read ? read : null; }
        catch (JsonException) { return null; }
    }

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
