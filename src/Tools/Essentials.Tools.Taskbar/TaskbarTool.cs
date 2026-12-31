using Essentials.Core;

namespace Essentials.Tools.Taskbar;

public sealed class TaskbarTool : ITool, ICleanUp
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

    public void Stop() => _fader.Dispose();
}
