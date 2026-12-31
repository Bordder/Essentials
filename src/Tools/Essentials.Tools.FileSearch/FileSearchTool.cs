using System.IO;
using System.Windows;
using Essentials.Core;
using Essentials.FileIndex;

namespace Essentials.Tools.FileSearch;

/// <summary>Finds files and folders by name. The index lives here, so it stays ready while no page is open.</summary>
public sealed class FileSearchTool : ITool
{
    private IToolContext _context = null!;
    private IDisposable? _hotkey;
    private SearchWindow? _window;

    public string Id => "file-search";
    public FileSearchSettings Settings { get; private set; } = null!;
    public FileIndexService Index { get; private set; } = null!;

    /// <summary>Why the shortcut does not work, or null.</summary>
    public string? ShortcutProblem { get; private set; }

    /// <summary>Raised on the UI thread when the first scan was started.</summary>
    public event Action? SetUp;

    public void Start(IToolContext context)
    {
        _context = context;
        Settings = context.Settings.Load<FileSearchSettings>();
        Index = new FileIndexService(context.DataFolder, new ChangeJournal(Log), Log);
        SetShortcut(Settings.Shortcut);
        if (Settings.IsSetUp) ApplyDrives();
    }

    public object CreateView() => new FileSearchView(this);

    public void Stop()
    {
        _window?.CloseForGood();
        Index.Stop(TimeSpan.FromSeconds(5));
    }

    public void Log(string message, Exception? error) => _context.Log(message, error);

    public void Save()
    {
        try { _context.Settings.Save(Settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log("Could not save settings", error); }
    }

    public void ApplyDrives() => Index.Configure(Settings.Drives, new Exclusions(Settings.ExcludedFolders));

    public void FinishSetUp()
    {
        Settings.Drives = [.. Drive.All().Where(d => d.IsFixed).Select(d => d.Root)];
        Settings.IsSetUp = true;
        Save();
        ApplyDrives();
        SetUp?.Invoke();
    }

    /// <summary>Switches to another shortcut. An empty one turns it off.</summary>
    public void SetShortcut(string text)
    {
        _hotkey?.Dispose();
        _hotkey = null;
        ShortcutProblem = null;
        Settings.Shortcut = text.Trim();
        if (Settings.Shortcut.Length == 0) return;
        if (!Hotkey.TryParse(Settings.Shortcut, out var key))
            ShortcutProblem = "That is not a shortcut. Try something like Ctrl+Alt+F.";
        else if ((_hotkey = _context.Hotkeys.TryRegister(key, ToggleWindow)) is null)
            ShortcutProblem = $"Another app already uses {key}. Choose a different one.";
        else Settings.Shortcut = key.ToString();
    }

    private void ToggleWindow()
    {
        _window ??= new SearchWindow(this);
        if (_window.IsActive) _window.Hide();
        else _window.ShowInFront();
    }
}
