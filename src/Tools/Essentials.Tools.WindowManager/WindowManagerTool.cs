using System.IO;
using Essentials.Core;
using Essentials.Tools.WindowManager.Logic;
using Essentials.Tools.WindowManager.Views;
using Essentials.Tools.WindowManager.Windows;

namespace Essentials.Tools.WindowManager;

/// <summary>Sizes, places and pins windows, from its page, from shortcuts and by dragging.</summary>
public sealed class WindowManagerTool : ITool, IWindowsForGames
{
    private readonly List<WindowMover.Before> _beforeGame = [];
    private readonly WindowMover _mover = new();
    private readonly SemaphoreSlim _oneAtATime = new(1);
    private readonly HashSet<nint> _pinned = [];
    private readonly List<IDisposable> _registered = [];
    private readonly HashSet<Hotkey> _taken = [];
    private IToolContext _context = null!;
    private DragWatcher? _drag;
    private ZoneOverlay? _overlay;
    private Toast? _toast;

    public string Id => "window-manager";

    internal WindowSettings Settings { get; private set; } = new();
    internal bool CanUndo => _mover.CanUndo;

    /// <summary>What just happened, in words, and whether it is a problem.</summary>
    internal event Action<string, bool>? Said;

    public void Start(IToolContext context)
    {
        _context = context;
        Settings = context.Settings.Load<WindowSettings>();
        Settings.Repair();
        ApplyShortcuts();
        ApplyDragging();
    }

    public object CreateView() => new WindowManagerView(this);

    public void Stop()
    {
        _drag?.Dispose();
        _overlay?.Close();
        _toast?.Close();
        // Without this app there would be no way to unpin them.
        foreach (var window in _pinned) WindowMover.Pin(window, false);
    }

    // ---- Settings ----

    internal void Save()
    {
        try { _context.Settings.Save(Settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _context.Log("Could not save settings", error);
            Said?.Invoke("Your changes could not be saved. Details are in the log.", true);
        }
    }

    internal void ApplyDragging()
    {
        _drag?.Dispose();
        _drag = null;
        if (!Settings.DragWithShift) return;
        _drag = new DragWatcher();
        if (!_drag.IsWorking) _context.Log("Windows did not allow watching for drags");
        _drag.Choosing += OnChoosing;
        _drag.Dropped += OnDropped;
    }

    internal void ApplyShortcuts()
    {
        PauseShortcuts();
        _taken.Clear();
        foreach (var planned in ShortcutPlan.For(Settings))
        {
            var registration = _context.Hotkeys.TryRegister(planned.Hotkey, () => OnShortcut(planned));
            if (registration is null) _taken.Add(planned.Hotkey);
            else _registered.Add(registration);
        }
    }

    /// <summary>Lets go of the shortcuts, so that pressing one can be recorded instead of running it.</summary>
    internal void PauseShortcuts()
    {
        foreach (var registration in _registered) registration.Dispose();
        _registered.Clear();
    }

    /// <summary>Whether another app or tool already has this shortcut.</summary>
    internal bool IsTaken(string shortcut) => Hotkey.TryParse(shortcut, out var key) && _taken.Contains(key);

    // ---- What the page and the shortcuts do ----

    internal IReadOnlyList<PixelRect> ZonesOn(Screen screen) => Settings.LayoutFor(screen.Device).Root.PixelZones(screen.WorkArea, Settings.Gap);

    internal Task ResizeAsync(nint window, int width, int height, bool contentOnly, Anchor anchor, bool aloud = false) => RunAsync(async () =>
    {
        var result = await _mover.ResizeAsync(window, width, height, contentOnly, anchor);
        if (result is { Moved: true, Now: { } now })
        {
            var (w, h) = contentOnly ? (now.ContentWidth, now.ContentHeight) : (now.Visible.Width, now.Visible.Height);
            Report(window, (w, h) == (width, height)
                ? $"{NameOf(window)} is now {w} × {h}."
                : $"{NameOf(window)} stopped at {w} × {h} instead of {width} × {height}. The app or Windows limits its size.", (w, h) != (width, height), aloud);
        }
        else Report(window, result, aloud);
    });

    internal Task ToZoneAsync(nint window, Screen screen, int zone, bool aloud = false) => RunAsync(async () =>
    {
        var zones = ZonesOn(screen);
        if (zone >= zones.Count)
        {
            Report(window, $"This layout has no zone {zone + 1}.", true, aloud);
            return;
        }
        Report(window, await _mover.ToAsync(window, zones[zone]), aloud, $"{NameOf(window)} is in zone {zone + 1}.");
    });

    internal Task CentreAsync(nint window, bool aloud = false) => RunAsync(async () =>
        Report(window, await _mover.CentreAsync(window), aloud, $"{NameOf(window)} is centred."));

    internal Task UndoAsync(bool aloud = false) => RunAsync(async () =>
    {
        var had = _mover.CanUndo;
        var count = await _mover.UndoAsync();
        Report(0, count > 0 ? (count == 1 ? "Put 1 window back." : $"Put {count} windows back.") : had ? "That window has closed or can't be moved." : "Nothing to undo.", count == 0, aloud);
    });

    internal void TogglePin(nint window, bool aloud = false)
    {
        var pin = !Desktop.IsPinned(window);
        var outcome = WindowMover.Pin(window, pin);
        if (outcome == MoveOutcome.Done)
        {
            if (pin) _pinned.Add(window);
            else _pinned.Remove(window);
            // Unlike a move, a pin has to say it worked, because nothing looks different.
            Report(window, pin ? $"{NameOf(window)} stays on top." : $"{NameOf(window)} is no longer pinned.", false, aloud);
            if (aloud) ShowToast(window, pin ? "Pinned on top" : "Unpinned");
        }
        else Report(window, new MoveResult(outcome, null), aloud);
    }

    /// <summary>Puts the front windows of a screen into its zones, front window first.</summary>
    internal Task FillZonesAsync(Screen screen) => RunAsync(async () =>
    {
        var zones = ZonesOn(screen);
        var windows = Desktop.Windows()
            .Where(w => !IsOurs(w) && !Native.IsIconic(w) && Desktop.ScreenOf(w)?.Device == screen.Device)
            .ToArray();
        var next = 0;
        using (_mover.OneStep())
        {
            foreach (var window in windows)
            {
                if (next >= zones.Count) break;
                // A window that can't be moved must not leave its zone empty.
                if ((await _mover.ToAsync(window, zones[next])).Moved) next++;
            }
        }
        Said?.Invoke(next == 0 ? "There is no open window to place on this screen." : $"Placed {next} of {windows.Length} open {(windows.Length == 1 ? "window" : "windows")}.", next == 0);
    });

    internal Arrangement Capture(string name) => new()
    {
        Name = name,
        Windows = [.. Desktop.Windows().Where(w => !IsOurs(w) && !Native.IsIconic(w)).Select(w => (Window: w, Desktop.Metrics(w)?.Visible)).Where(p => p.Visible is not null)
            .Select(p => new SavedWindow
            {
                App = AppInfo.Of(p.Window).Id, Title = Desktop.Title(p.Window), Maximised = Native.IsZoomed(p.Window),
                X = p.Visible!.Value.X, Y = p.Visible.Value.Y, Width = p.Visible.Value.Width, Height = p.Visible.Value.Height,
            })],
    };

    internal Task RestoreAsync(Arrangement arrangement) => RunAsync(async () =>
    {
        var open = Desktop.Windows().Where(w => !IsOurs(w)).Select(w => new OpenWindow(w, AppInfo.Of(w).Id, Desktop.Title(w))).ToArray();
        var matches = Arrangement.Match(arrangement.Windows, open);
        var workAreas = Desktop.Screens().Select(s => s.WorkArea).ToArray();
        int placed = 0, blocked = 0;
        var missing = new List<string>();
        using (_mover.OneStep())
        {
            for (var i = 0; i < matches.Count; i++)
            {
                var saved = arrangement.Windows[i];
                if (matches[i] is not { } window) { missing.Add(saved.App); continue; }
                var spot = Placement.OntoScreens(new PixelRect(saved.X, saved.Y, saved.Width, saved.Height), workAreas);
                if (!(await _mover.ToAsync(window, spot)).Moved) { blocked++; continue; }
                if (saved.Maximised) WindowMover.Maximise(window);
                placed++;
            }
        }
        var message = $"Placed {placed} of {matches.Count} windows.";
        if (missing.Count > 0) message += $" Not open: {string.Join(", ", missing.Distinct(StringComparer.OrdinalIgnoreCase))}.";
        if (blocked > 0) message += $" {blocked} could not be moved.";
        Said?.Invoke(message, missing.Count + blocked > 0);
    });

    // ---- For game profiles ----

    public IReadOnlyList<string> Arrangements => [.. Settings.Arrangements.Select(a => a.Name).Distinct()];

    public string? SaveArrangement(string name)
    {
        var free = name;
        for (var i = 2; Settings.Arrangements.Any(a => a.Name == free); i++) free = $"{name} {i}";
        var arrangement = Capture(free);
        if (arrangement.Windows.Count == 0) return null;
        Settings.Arrangements.Add(arrangement);
        Save();
        ArrangementsChanged?.Invoke();
        return free;
    }

    /// <summary>A game profile saved one while the page may be open.</summary>
    internal event Action? ArrangementsChanged;

    public async Task<string?> BeginAsync(string arrangement, int gameProcess)
    {
        string? problem = null;
        await RunAsync(async () =>
        {
            await PutBackAsync();
            if (Settings.Arrangements.Find(a => a.Name == arrangement) is not { } saved)
            {
                problem = $"The window arrangement \"{arrangement}\" no longer exists.";
                return;
            }
            // The game's own window is left out, so that the game is never moved or resized.
            var open = Desktop.Windows().Where(w => !IsOurs(w) && ProcessOf(w) != gameProcess).Select(w => new OpenWindow(w, AppInfo.Of(w).Id, Desktop.Title(w))).ToArray();
            var matches = Arrangement.Match(saved.Windows, open);
            var workAreas = Desktop.Screens().Select(s => s.WorkArea).ToArray();
            for (var i = 0; i < matches.Count; i++)
            {
                if (matches[i] is not { } window) continue; // it isn't open, which is fine
                var spot = saved.Windows[i];
                var (result, before) = await _mover.PlaceQuietlyAsync(window, Placement.OntoScreens(new PixelRect(spot.X, spot.Y, spot.Width, spot.Height), workAreas), spot.Maximised);
                if (before is { } b) _beforeGame.Add(b);
                if (!result.Moved) _context.Log($"{AppInfo.Of(window).Id}: {result.Outcome}");
            }
        });
        return problem;
    }

    public Task EndAsync() => RunAsync(PutBackAsync);

    private async Task PutBackAsync()
    {
        var windows = _beforeGame.ToArray();
        _beforeGame.Clear();
        await _mover.PutBackAsync(windows);
    }

    private static int ProcessOf(nint window)
    {
        Native.GetWindowThreadProcessId(window, out var process);
        return (int)process;
    }

    // ---- Shortcuts and dragging ----

    private void OnShortcut(PlannedShortcut shortcut)
    {
        if (shortcut.Action == WindowAction.Undo) { _ = UndoAsync(aloud: true); return; }

        var window = Native.GetForegroundWindow();
        if (window == 0 || !Desktop.Shows(window) || Desktop.ScreenOf(window) is not { } screen)
        {
            Report(window, "Click the window you want first.", true, aloud: true);
            return;
        }
        if (shortcut.Preset is { } preset) _ = ResizeAsync(window, preset.Width, preset.Height, preset.ContentOnly, Anchor.Keep, aloud: true);
        else if (shortcut.Zone is { } zone) _ = ToZoneAsync(window, screen, zone, aloud: true);
        else if (shortcut.Action == WindowAction.Pin) TogglePin(window, aloud: true);
        else if (shortcut.Action == WindowAction.Centre) _ = CentreAsync(window, aloud: true);
        else _ = StepAsync(window, shortcut.Action == WindowAction.NextZone ? 1 : -1);
    }

    private Task StepAsync(nint window, int direction) => RunAsync(async () =>
    {
        // Read here and not when the key was pressed, so that quick presses each count from the last move.
        var screens = Desktop.Screens();
        var current = Desktop.ScreenOf(window);
        var index = screens.ToList().FindIndex(s => s.Device == current?.Device);
        if (index < 0 || Desktop.Metrics(window) is not { } metrics) return;
        var zones = screens.Select(ZonesOn).ToArray();
        var next = ZonePicker.Step([.. zones.Select(z => z.Count)], index, zones[index], metrics.Visible, direction);
        Report(window, await _mover.ToAsync(window, zones[next.Screen][next.Zone]), aloud: true, $"{NameOf(window)} is in zone {next.Zone + 1}.");
    });

    private void OnChoosing((int X, int Y)? point)
    {
        if (point is not { } at || Desktop.ScreenAt(at.X, at.Y) is not { } screen) { _overlay?.Hide(); return; }
        var zones = ZonesOn(screen);
        (_overlay ??= new ZoneOverlay()).ShowZones(screen, zones, ZonePicker.At(zones, at.X, at.Y));
    }

    private void OnDropped(nint window, (int X, int Y) point)
    {
        if (Desktop.ScreenAt(point.X, point.Y) is { } screen)
            _ = ToZoneAsync(window, screen, ZonePicker.At(ZonesOn(screen), point.X, point.Y), aloud: true);
    }

    // ---- Saying what happened ----

    private async Task RunAsync(Func<Task> work)
    {
        await _oneAtATime.WaitAsync();
        try { await work(); }
        catch (Exception error)
        {
            _context.Log("Could not move a window", error);
            Said?.Invoke($"That did not work: {error.Message}", true);
        }
        finally { _oneAtATime.Release(); }
    }

    private void Report(nint window, MoveResult result, bool aloud, string done = "")
    {
        var name = NameOf(window);
        var message = result.Outcome switch
        {
            MoveOutcome.Done => done,
            MoveOutcome.Adjusted => $"{done} The app kept its own size of {result.Now!.Value.Visible.Width} × {result.Now.Value.Visible.Height}.",
            MoveOutcome.Administrator => $"Windows blocked this, because {name} runs as administrator and Essentials does not.",
            MoveOutcome.NotResponding => $"{name} is not responding, so it was left alone.",
            MoveOutcome.Gone => "That window has closed.",
            _ when FillsScreen(window) => $"{name} is in full screen, which can't be moved. Switch it to windowed mode first.",
            _ => $"{name} did not allow this.",
        };
        Report(window, message, result.Outcome != MoveOutcome.Done, aloud && !result.Moved);
        // Window titles can be private, so the log only gets the program's name.
        if (!result.Moved) _context.Log($"{AppInfo.Of(window).Id}: {result.Outcome}");
    }

    private static bool FillsScreen(nint window) =>
        Desktop.Metrics(window) is { } now && Desktop.ScreenOf(window) is { } screen && now.Visible == screen.Area;

    private void Report(nint window, string message, bool problem, bool aloud)
    {
        Said?.Invoke(message, problem);
        if (aloud && problem) ShowToast(window, message);
    }

    private void ShowToast(nint window, string message)
    {
        if (Desktop.ScreenOf(window) is { } screen) (_toast ??= new Toast()).Say(message, screen.WorkArea);
    }

    internal static bool IsOurs(nint window)
    {
        Native.GetWindowThreadProcessId(window, out var process);
        return process == Environment.ProcessId;
    }

    private static string NameOf(nint window)
    {
        var title = Desktop.Title(window);
        return title.Length == 0 ? "The window" : title.Length > 40 ? title[..39].TrimEnd() + "…" : title;
    }
}
