using System.Text.Json;
using System.Text.Json.Nodes;
using Essentials.Core;
using Essentials.Core.Backup;

namespace Essentials.Tools.Taskbar;

public sealed class TaskbarTool : ITool, ICleanUp, IBackUp
{
    private IToolContext _context = null!;
    private TaskbarFader _fader = null!;
    private SettingsEngine _engine = null!;

    public string Id => "taskbar";

    public void Start(IToolContext context)
    {
        _context = context;
        _fader = new TaskbarFader();
        var windows = new WindowsSettings(_fader);
        _engine = new SettingsEngine(windows, context.Settings, WindowsSettings.ReadVersion());
        if (windows.FadeLevel() is < 100 and var level) _fader.Apply(level);
    }

    public object CreateView() => new TaskbarView(new TaskbarModel(_engine), _engine.Version, _context.Log);

    public void CleanUp(SettingsStore settings, Action<string> log)
    {
        using var fader = new TaskbarFader();
        var windows = new WindowsSettings(fader);
        if (new SettingsEngine(windows, settings, WindowsSettings.ReadVersion()).RestoreOriginals().Problem is { } problem) log(problem);
        windows.Announced.Wait(TimeSpan.FromSeconds(5));
    }

    // How this PC was before Essentials changed it says nothing about another one.
    public IReadOnlyList<string> ThisPcOnly => [nameof(TaskbarState.Originals)];

    public JsonNode? BackUp() => JsonSerializer.SerializeToNode(_engine.ChangedValues());

    public string? Restore(JsonNode saved) => _engine.ApplyChangedValues(saved.Deserialize<Dictionary<string, int?>>() ?? []).Problem;

    public void Stop() => _fader.Dispose();
}
