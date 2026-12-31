using System.ComponentModel;

namespace Essentials.Tools.Taskbar;

/// <summary>What the drawing on the page shows. Edge uses Windows' numbers: 0 left, 1 top, 2 right, 3 bottom.</summary>
public sealed record Preview(
    int Edge, bool Small, bool Centred, bool AutoHide, bool Dark, bool Accent, int Opacity, int Search, bool TaskView,
    int StartSize, bool Pinned, bool Recent, bool AllApps, bool UserInfo);

/// <summary>One line on the page.</summary>
public sealed class Row(TaskbarModel owner, Setting setting) : INotifyPropertyChanged
{
    private Reading _reading = new(null, null, null);

    public event PropertyChangedEventHandler? PropertyChanged;

    public Setting Setting => setting;
    public string? Problem => _reading.Problem;
    public bool CanChange => Problem is null;

    public Choice? Selected
    {
        get => _reading.Selected;
        set
        {
            if (value is not null && value != Selected) owner.Change(this, value);
        }
    }

    public bool IsOn
    {
        get => setting.IsToggle && Selected == setting.Choices[0];
        set => Selected = setting.Choices[value ? 0 : 1];
    }

    internal void Refresh(Reading reading)
    {
        _reading = reading;
        PropertyChanged?.Invoke(this, new(null)); // null means every property
    }
}

/// <summary>The page's behaviour, free of WPF so that it can be tested.</summary>
public sealed class TaskbarModel : INotifyPropertyChanged
{
    private static readonly WindowsVersion Newest = new(int.MaxValue, 0);

    private readonly SettingsEngine _engine;

    public TaskbarModel(SettingsEngine engine)
    {
        _engine = engine;
        Rows = [.. engine.Available.Select(s => new Row(this, s))];
        Reload();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<Row> Rows { get; }

    /// <summary>What a newer Windows would add. Choices that only old versions had are not worth listing.</summary>
    public IReadOnlyList<Setting> Missing =>
        [.. _engine.Unavailable.Where(s => s.IsAvailable(Newest) && Rows.All(r => r.Setting.Name != s.Name))];

    public IReadOnlyList<Setup> Setups => [.. _engine.Setups];
    public bool CanUndo => _engine.CanUndo;
    public bool CanRestore => _engine.CanRestore;
    public string? Message { get; private set; }
    public bool IsProblem { get; private set; }
    public Preview Preview { get; private set; } = null!;

    /// <summary>Reads everything again, because Windows' own Settings app changes the same values.</summary>
    public void Reload()
    {
        foreach (var row in Rows) row.Refresh(_engine.Read(row.Setting));
        Preview = new(
            Value("position", 3), Value("size", 0) == 1 || Value("small-icons-10", 0) == 1,
            Value("alignment", _engine.Version.Is11 ? 1 : 0) == 1, Value("auto-hide", 0) == 1,
            Value("dark", 1) == 0, Value("accent", 0) == 1, Value("fade", 100),
            Value("search", Value("search-10", 2)), Value("task-view", 1) == 1, Value("start-size", 0),
            Value("pinned", 1) == 1, Value("recent", 1) == 1, Value("all-apps", 1) == 1, Value("user-info", 0) == 0);
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Change(Row row, Choice choice)
    {
        var result = _engine.Change(row.Setting, choice);
        Show(result.Problem, $"{row.Setting.Name}: {choice.Label}.");
    }

    public void Undo()
    {
        var result = _engine.UndoLast();
        Show(result.Problem, "Last change undone.");
    }

    public void Restore()
    {
        var result = _engine.RestoreOriginals();
        Show(result.Problem, "Everything is back to how it was before Essentials changed it.");
    }

    public void SaveSetup(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) Show("Type a name for the setup first.", "");
        else Show(_engine.SaveSetup(name), $"Saved “{name.Trim()}”.");
    }

    public void ApplySetup(Setup setup)
    {
        var result = _engine.ApplySetup(setup);
        Show(result.Problem, result.Changed == 0 ? $"“{setup.Name}” is already how things are." : $"“{setup.Name}” is on.");
    }

    public void DeleteSetup(Setup setup) => Show(_engine.DeleteSetup(setup), $"Deleted “{setup.Name}”.");

    public void Show(string? problem, string success)
    {
        IsProblem = problem is not null;
        Message = problem ?? success;
        Reload();
    }

    private int Value(string id, int fallback) =>
        Rows.FirstOrDefault(r => r.Setting.Id == id)?.Selected?.Value ?? fallback;
}
