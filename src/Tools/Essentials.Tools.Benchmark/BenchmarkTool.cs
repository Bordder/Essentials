using System.IO;
using Essentials.Core;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.Benchmark;

public sealed class BenchmarkSettings
{
    public string Shortcut { get; set; } = "Ctrl+Alt+B";
    public string Label { get; set; } = "";
    public int DelaySeconds { get; set; } = 3;

    /// <summary>Zero records until the person stops it.</summary>
    public int LengthSeconds { get; set; } = 60;
    public bool Sounds { get; set; } = true;
}

public sealed class BenchmarkTool : ITool
{
    private IToolContext _context = null!;
    private IDisposable? _shortcut;

    public string Id => "benchmark";

    public BenchmarkSettings Settings { get; private set; } = new();
    public RunStore Store { get; private set; } = null!;
    public Recording Recording { get; private set; } = null!;
    public List<BenchmarkRun> Runs { get; private set; } = [];

    public void Start(IToolContext context)
    {
        _context = context;
        TelemetryService.Shared.Log = context.Log;
        Settings = context.Settings.Load<BenchmarkSettings>();
        Store = new RunStore(Path.Combine(context.DataFolder, "runs"));
        Recording = new Recording(Settings, Keep);
        SetShortcut(Settings.Shortcut);
    }

    public object CreateView()
    {
        if (Runs.Count == 0) Runs = [.. Store.Load(problem => _context.Log(problem))];
        return new BenchmarkView(this);
    }

    public void Stop() => Recording.Cancel();

    public void Save() => _context.Settings.Save(Settings);

    /// <summary>False when another program has the shortcut. The old one then stays.</summary>
    public bool SetShortcut(string text)
    {
        if (text.Length > 0 && _shortcut is not null && text == Settings.Shortcut) return true;
        IDisposable? registered = null;
        if (text.Length > 0 && (!Hotkey.TryParse(text, out var key) || (registered = _context.Hotkeys.TryRegister(key, Recording.Toggle)) is null)) return false;
        _shortcut?.Dispose();
        _shortcut = registered;
        Settings.Shortcut = text;
        return true;
    }

    public void Delete(BenchmarkRun run)
    {
        Store.Delete(run);
        Runs.Remove(run);
    }

    private void Keep(BenchmarkRun run)
    {
        if (Runs.Count == 0) Runs = [.. Store.Load(problem => _context.Log(problem))];
        Store.Save(run);
        Runs.Insert(0, run);
    }
}
