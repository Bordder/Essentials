using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Essentials.Core;
using Essentials.Tools.AppLauncher;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>Owns the history, its settings, the shortcut and the pop-up. Everything here runs on the UI thread.</summary>
public sealed class ClipboardHistoryTool : ITool
{
    private IToolContext _context = null!;
    private HistoryStore _store = null!;
    private Dispatcher _dispatcher = null!;
    private DispatcherTimer _saveSoon = null!;
    private DispatcherTimer _hourly = null!;
    private ClipboardWatcher? _watcher;
    private PopupWindow? _popup;
    private IDisposable? _registration;
    private Task _saving = Task.CompletedTask;
    private bool _stopped;

    public string Id => "clipboard-history";

    internal ClipboardSettings Settings { get; private set; } = null!;
    internal History History { get; private set; } = null!;
    internal PictureCache Pictures { get; private set; } = null!;
    internal bool IsWatching => _watcher is not null;
    internal bool HasShortcut => _registration is not null;

    /// <summary>Why the history isn't working, or what it just left out. In words for the person.</summary>
    internal string? Note { get; private set; }

    internal event Action? HistoryChanged;
    internal event Action? SettingsChanged;

    public void Start(IToolContext context)
    {
        _context = context;
        _dispatcher = Dispatcher.CurrentDispatcher;
        Settings = context.Settings.Load<ClipboardSettings>();
        _store = new HistoryStore(context.DataFolder, Protection.Encrypt, Protection.Decrypt, context.Log);
        Pictures = new PictureCache(_store);
        _saveSoon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _saveSoon.Tick += (_, _) => SaveHistory();
        _hourly = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _hourly.Tick += (_, _) => Trim();
        _hourly.Start();

        if (!Settings.KeepAfterRestart) _store.DeleteIndex(); // left behind when the PC lost power, for example
        History = new History(_store.Load());
        _store.DeleteOtherPictures(History.Entries);
        Trim();
        Apply();
    }

    public object CreateView() => new ClipboardView(this);

    public void Stop()
    {
        _stopped = true;
        _watcher?.Dispose();
        _popup?.Shut();
        _hourly.Stop();
        if (!Settings.KeepAfterRestart)
        {
            _saveSoon.Stop();
            _saving.Wait();
            _store.DeleteIndex();
            _store.DeleteOtherPictures([]);
            return;
        }
        if (_saveSoon.IsEnabled) SaveHistory();
        _saving.Wait();
    }

    // ---- On, off and the shortcut ----

    /// <summary>Makes the watcher and the shortcut match the settings.</summary>
    private void Apply()
    {
        if (!Settings.On)
        {
            _watcher?.Dispose();
            _watcher = null;
        }
        else if (_watcher is null)
        {
            try
            {
                // Copied: the watcher reads the list on its own thread.
                _watcher = new ClipboardWatcher([.. Settings.IgnoredApps], Settings.SavePictures,
                    (result, content) => _dispatcher.BeginInvoke(() => OnCopied(result, content)), _context.Log);
                Note = null;
            }
            catch (Exception error)
            {
                _context.Log("Could not watch the clipboard", error);
                Note = "Windows did not let Essentials watch the clipboard. Turn the history off and on again.";
            }
        }
        else _watcher.Update([.. Settings.IgnoredApps], Settings.SavePictures);

        // While it is off the keys stay free for other apps.
        if (!Settings.On) ReleaseShortcut();
        else if (_registration is null) RegisterShortcut();
    }

    internal void SetOn(bool on)
    {
        Settings.On = on;
        SaveSettings();
    }

    internal void SaveSettings()
    {
        try { _context.Settings.Save(Settings); }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException) { _context.Log("Could not save settings", error); }
        Apply();
        if (Settings.KeepAfterRestart) SaveLater();
        else
        {
            _saveSoon.Stop();
            _saving = _saving.ContinueWith(_ => _store.DeleteIndex(), TaskScheduler.Default);
        }
        SettingsChanged?.Invoke();
    }

    private void RegisterShortcut()
    {
        if (Hotkey.TryParse(Settings.Shortcut, out var hotkey)) _registration = _context.Hotkeys.TryRegister(hotkey, OnShortcut);
    }

    private void ReleaseShortcut()
    {
        _registration?.Dispose();
        _registration = null;
    }

    /// <summary>An empty text means no shortcut. False when another app has the keys: the old ones then stay.</summary>
    internal bool ChangeShortcut(string text)
    {
        var before = Settings.Shortcut;
        ReleaseShortcut();
        Settings.Shortcut = text;
        if (Settings.On && text.Length > 0) RegisterShortcut();
        var worked = !Settings.On || text.Length == 0 || HasShortcut;
        if (!worked)
        {
            Settings.Shortcut = before;
            RegisterShortcut();
        }
        SaveSettings();
        return worked;
    }

    private void OnShortcut()
    {
        if (_popup is { IsVisible: true }) _popup.Dismiss();
        else if (!ExclusiveFullscreenIsRunning()) ShowPopup(); // it would throw the person out of their game
    }

    internal void ShowPopup() => (_popup ??= new PopupWindow(this)).Present();

    // ---- The history ----

    private void OnCopied(ReadResult result, ClipboardContent? content)
    {
        if (_stopped || !Settings.On) return;
        switch (result)
        {
            case ReadResult.Copied:
                Note = null;
                Add(content!);
                break;
            case ReadResult.Wiped:
                if (History.ForgetWiped(DateTime.UtcNow) is { } secret) Dropped([secret]);
                break;
            case ReadResult.TooBig:
                Note = "The last thing you copied was too big to save.";
                History.ClipboardMovedOn();
                HistoryChanged?.Invoke();
                break;
            default:
                History.ClipboardMovedOn();
                break;
        }
    }

    private void Add(ClipboardContent content)
    {
        var entry = History.Add(content.Entry, content.FromEssentials);
        if (content.Picture is { } picture && entry.Id == content.Entry.Id)
        {
            Pictures.Remember(entry.Id, picture);
            _saving = _saving.ContinueWith(_ => { _store.SavePicture(entry.Id, picture); Pictures.Saved(entry.Id); }, TaskScheduler.Default);
        }
        foreach (var old in History.Trim(DateTime.UtcNow, Settings.KeepDays)) DeletePicture(old);
        Changed();
    }

    internal void Trim() => Dropped(History.Trim(DateTime.UtcNow, Settings.KeepDays));

    internal void Delete(Entry entry)
    {
        if (History.Remove(entry.Id)) Dropped([entry]);
    }

    internal void Clear()
    {
        _store.DeleteDamaged();
        Dropped(History.Clear());
    }

    internal void TogglePin(Entry entry)
    {
        History.SetPinned(entry.Id, !entry.Pinned);
        Changed();
    }

    internal void IgnoreApp(string app)
    {
        if (app.Length == 0 || Settings.IgnoredApps.Contains(app, StringComparer.OrdinalIgnoreCase)) return;
        Settings.IgnoredApps.Add(app);
        SaveSettings();
    }

    /// <summary>Returns a sentence for the person when it fails, or null.</summary>
    internal string? Copy(Entry entry, bool plain = false)
    {
        var picture = entry.Kind == EntryKind.Picture ? Pictures.Bytes(entry.Id) : null;
        try { return Paster.Copy(entry, picture, plain); }
        catch (Exception error) when (error is NotSupportedException or System.IO.IOException or OutOfMemoryException)
        {
            _context.Log("Could not copy an entry", error);
            return "That could not be copied.";
        }
    }

    internal static void OpenLink(Entry entry)
    {
        if (entry.Kind != EntryKind.Link) return;
        try { Process.Start(new ProcessStartInfo(entry.Text.Trim()) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { } // no browser, or the person cancelled
    }

    private void Dropped(IReadOnlyList<Entry> entries)
    {
        if (entries.Count == 0) return;
        foreach (var entry in entries) DeletePicture(entry);
        Changed();
    }

    private void DeletePicture(Entry entry)
    {
        if (entry.Kind != EntryKind.Picture) return;
        Pictures.Forget(entry.Id);
        _saving = _saving.ContinueWith(_ => _store.DeletePicture(entry.Id), TaskScheduler.Default);
    }

    private void Changed()
    {
        SaveLater();
        HistoryChanged?.Invoke();
    }

    private void SaveLater()
    {
        if (!Settings.KeepAfterRestart) return;
        // Not restarted by every copy, or constant copying would put the save off forever.
        if (!_saveSoon.IsEnabled) _saveSoon.Start();
    }

    private void SaveHistory()
    {
        _saveSoon.Stop();
        var entries = History.Entries.ToArray();
        _saving = _saving.ContinueWith(_ => _store.Save(entries), TaskScheduler.Default);
    }

    /// <summary>Windows answers this. Nothing looks at the game.</summary>
    private static bool ExclusiveFullscreenIsRunning() => SHQueryUserNotificationState(out var state) == 0 && state == 3;

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
