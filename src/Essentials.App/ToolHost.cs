using System.IO;
using Essentials.Core;

namespace Essentials.App;

/// <summary>Starts and stops the tools. A tool that throws is marked as failed and the app carries on.</summary>
public sealed class ToolHost(string dataRoot, HotkeyService hotkeys, ExplorerMenuService explorerMenu, AppLog log, Action<ToolEntry> openPage)
{
    public static string SettingsFile(string dataRoot, string toolId) => Path.Combine(dataRoot, "tools", toolId, "settings.json");

    private readonly List<(ITool Tool, HotkeyService.ToolHotkeys Hotkeys)> _running = [];

    public void StartAll(IEnumerable<ToolEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.Tool is not { } tool) continue;
            var toolHotkeys = hotkeys.ForTool(tool.Id);
            try
            {
                var folder = Directory.CreateDirectory(Path.Combine(dataRoot, "tools", tool.Id)).FullName;
                tool.Start(new Context(tool.Id, folder, toolHotkeys, explorerMenu.ForTool(tool.Id), log, () => openPage(entry), _running));
                _running.Add((tool, toolHotkeys));
            }
            catch (Exception error)
            {
                toolHotkeys.Dispose();
                log.Write(tool.Id, "Could not start", error);
                entry.Fail($"{entry.Info.Name} could not start: {error.Message}");
            }
        }
    }

    /// <summary>Hands a command from outside to its tool. When it can't run, the tool's page says why.</summary>
    public void Run(ToolCommand command, IEnumerable<ToolEntry> entries)
    {
        var entry = entries.FirstOrDefault(e => e.Info.Id == command.ToolId);
        if (entry is null)
        {
            log.Write("app", $"A command named an unknown tool: {command.ToolId}");
            return;
        }
        // A tool that failed to start is not running, and its page already shows the reason.
        if (entry.Tool is IToolCommands tool && _running.Any(r => ReferenceEquals(r.Tool, entry.Tool)))
        {
            try
            {
                tool.Run(command.Action, command.Files);
                return;
            }
            catch (Exception error)
            {
                log.Write(command.ToolId, $"'{command.Action}' failed", error);
                entry.Fail($"{entry.Info.Name} could not do that: {error.Message}");
            }
        }
        else log.Write(command.ToolId, $"'{command.Action}' arrived, but the tool cannot take commands");
        openPage(entry);
    }

    public void StopAll()
    {
        foreach (var (tool, toolHotkeys) in _running)
        {
            toolHotkeys.Dispose();
            var started = Environment.TickCount64;
            try { tool.Stop(); }
            catch (Exception error) { log.Write(tool.Id, "Could not stop cleanly", error); }
            var took = Environment.TickCount64 - started;
            if (took > 250) log.Write(tool.Id, $"Took {took} ms to stop");
        }
        _running.Clear();
    }

    private sealed class Context(string id, string folder, IHotkeys hotkeys, IExplorerMenu menu, AppLog log, Action openPage,
        List<(ITool Tool, HotkeyService.ToolHotkeys Hotkeys)> running) : IToolContext
    {
        public string DataFolder => folder;
        public SettingsStore Settings { get; } = new(Path.Combine(folder, "settings.json"));
        public IHotkeys Hotkeys => hotkeys;
        public IExplorerMenu ExplorerMenu => menu;
        public void Log(string message, Exception? error = null) => log.Write(id, message, error);
        public void OpenPage() => openPage();
        public T? Find<T>() where T : class => running.Select(r => r.Tool).OfType<T>().FirstOrDefault();
    }
}
