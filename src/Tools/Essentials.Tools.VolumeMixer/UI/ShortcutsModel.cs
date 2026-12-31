using Essentials.Core;

namespace Essentials.Tools.VolumeMixer.UI;

/// <summary>One shortcut the person can change.</summary>
public sealed class ShortcutRow(string label, Func<string> get, Action<string> set, Action pressed) : Observable
{
    private IDisposable? _registration;

    public string Label => label;
    public string? Problem { get; private set; }
    public Action? Changed { get; set; }

    public string Shortcut
    {
        get => get();
        set
        {
            if (value == get()) return;
            set(value);
            Raise();
            Changed?.Invoke();
        }
    }

    public void Register(IHotkeys hotkeys)
    {
        Release();
        Problem = null;
        if (Hotkey.TryParse(get(), out var hotkey))
        {
            _registration = hotkeys.TryRegister(hotkey, pressed);
            if (_registration is null) Problem = "Something else uses this one. Pick another.";
        }
        Raise(nameof(Problem));
    }

    public void Release()
    {
        _registration?.Dispose();
        _registration = null;
    }
}

public sealed class ShortcutsModel(IHotkeys hotkeys, Action save, IReadOnlyList<ShortcutRow> rows)
{
    private bool _paused;

    public IReadOnlyList<ShortcutRow> Rows => rows;

    public void Start()
    {
        foreach (var row in rows)
        {
            row.Changed = () => { save(); RegisterAll(); };
            row.Register(hotkeys);
        }
    }

    /// <summary>While keys are being recorded, a shortcut must reach the box instead of running.</summary>
    public void Pause(bool pause)
    {
        if (_paused == pause) return;
        _paused = pause;
        RegisterAll();
    }

    /// <summary>All of them, because a key that one row gives up may be what another is waiting for.</summary>
    private void RegisterAll()
    {
        foreach (var row in rows) row.Release();
        if (_paused) return;
        foreach (var row in rows) row.Register(hotkeys);
    }
}
