using System.IO;
using System.Windows.Threading;
using Essentials.Core;

namespace Essentials.Tools.AppLauncher;

/// <summary>Owns the settings, the list of apps, the shortcut and the launcher window.</summary>
public sealed class AppLauncherTool : ITool
{
    // Copilot and PowerToys often hold Alt+Space already.
    private static readonly string[] DefaultShortcuts = ["Alt+Space", "Ctrl+Alt+Space", "Ctrl+Shift+Space"];
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromMinutes(2);

    private IToolContext _context = null!;
    private SettingsStore _usageStore = null!;
    private Dispatcher _dispatcher = null!;
    private LauncherWindow? _window;
    private IDisposable? _registration;
    private DateTime _refreshed;
    private bool _refreshing;
    private bool _refreshAgain;
    private bool _stopped;

    public string Id => "app-launcher";

    internal LauncherSettings Settings { get; private set; } = null!;
    internal UsageLog Usage { get; private set; } = null!;
    internal IconCache Icons { get; private set; } = null!;
    internal IReadOnlyList<LaunchItem> Items { get; private set; } = BuiltIns.All;

    /// <summary>The shortcut in use, or null when none could be registered.</summary>
    internal Hotkey? Shortcut { get; private set; }

    /// <summary>The list of apps or the settings changed.</summary>
    internal event Action? Changed;

    public void Start(IToolContext context)
    {
        _context = context;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _usageStore = new SettingsStore(Path.Combine(context.DataFolder, "usage.json"));
        Settings = context.Settings.Load<LauncherSettings>();
        Usage = _usageStore.Load<UsageLog>();
        Icons = new IconCache();
        RegisterShortcut();
        Refresh();
        // Building the window ahead of time makes the first press as fast as the rest.
        _dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { if (!_stopped) EnsureWindow(); });
    }

    public object CreateView() => new AppLauncherView(this);

    public void Stop()
    {
        _stopped = true;
        _window?.Shut();
        Icons.Dispose();
    }

    // ---- The shortcut ----

    internal void RegisterShortcut()
    {
        ReleaseShortcut();
        foreach (var text in Settings.Shortcut is { } chosen ? [chosen] : DefaultShortcuts)
        {
            if (!Hotkey.TryParse(text, out var hotkey)) continue;
            _registration = _context.Hotkeys.TryRegister(hotkey, OnShortcut);
            if (_registration is null) continue;
            Shortcut = hotkey;
            return;
        }
    }

    internal void ReleaseShortcut()
    {
        _registration?.Dispose();
        _registration = null;
        Shortcut = null;
    }

    /// <summary>False when another app has it. The old shortcut then stays.</summary>
    internal bool TryChangeShortcut(Hotkey hotkey)
    {
        var before = Settings.Shortcut;
        Settings.Shortcut = hotkey.ToString();
        RegisterShortcut();
        if (Shortcut is not null)
        {
            Save();
            return true;
        }
        Settings.Shortcut = before;
        RegisterShortcut();
        return false;
    }

    private void OnShortcut()
    {
        if (_window is { IsVisible: true }) _window.Dismiss();
        else if (!Settings.PauseInFullscreen || !Screens.FullscreenAppIsRunning()) ShowLauncher();
    }

    internal void ShowLauncher()
    {
        if (DateTime.UtcNow - _refreshed > RefreshAfter) Refresh();
        EnsureWindow().Present();
    }

    private LauncherWindow EnsureWindow() => _window ??= new LauncherWindow(this);

    // ---- The list ----

    internal async void Refresh()
    {
        if (_refreshing)
        {
            _refreshAgain = true;
            return;
        }
        _refreshing = true;
        do
        {
            _refreshAgain = false;
            var custom = Settings.Custom.ToArray();
            var folders = Settings.Folders.ToArray();
            var found = new TaskCompletionSource<IReadOnlyList<LaunchItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try { found.SetResult(ItemSources.Collect(custom, folders, _context.Log)); }
                catch (Exception error)
                {
                    _context.Log("Could not list the apps", error);
                    found.SetResult(BuiltIns.All);
                }
            }) { IsBackground = true, Name = "App Launcher list" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Items = await found.Task;
        } while (_refreshAgain && !_stopped);
        _refreshing = false;
        _refreshed = DateTime.UtcNow;
        Icons.RetryMissing();
        if (!_stopped) Changed?.Invoke();
    }

    // ---- Changes ----

    internal void Save()
    {
        try { _context.Settings.Save(Settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _context.Log("Could not save settings", error); }
        Changed?.Invoke();
    }

    private void RecordUse(LaunchItem item, string query)
    {
        if (!item.IsLasting) return;
        Usage.Record(item.Id, query, DateTime.UtcNow);
        SaveUsage();
    }

    internal void ForgetUse()
    {
        Usage = new UsageLog();
        SaveUsage();
        Changed?.Invoke();
    }

    internal void TogglePin(LaunchItem item)
    {
        if (!item.IsLasting) return;
        if (!Settings.Pinned.Remove(item.Id)) Settings.Pinned.Add(item.Id);
        Save();
    }

    internal void Hide(LaunchItem item)
    {
        Settings.Hidden.Add(new HiddenItem { Id = item.Id, Name = item.Name });
        Settings.Pinned.Remove(item.Id);
        Save();
    }

    private void SaveUsage()
    {
        try { _usageStore.Save(Usage); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _context.Log("Could not save what you open", error); }
    }

    /// <summary>Opens the item away from the UI thread, because a slow disk or server can take seconds.</summary>
    internal async void Open(LaunchItem item, string query, bool asAdmin)
    {
        var problem = await Task.Run(() => Opener.Open(item, asAdmin));
        if (problem is null) RecordUse(item, query);
        Report(item, problem);
    }

    internal async void ShowLocation(LaunchItem item)
    {
        if (item.Location is not { } path) return;
        var problem = await Task.Run(() => Opener.ShowLocation(Environment.ExpandEnvironmentVariables(path)));
        Report(item, problem);
    }

    private void Report(LaunchItem item, string? problem)
    {
        if (problem is null || _stopped) return;
        _context.Log($"Could not open {item.Name}: {problem}");
        EnsureWindow().Present($"{item.Name} did not open. {problem}");
    }
}
