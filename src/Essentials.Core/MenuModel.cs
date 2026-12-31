using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Essentials.Core;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One row of the menu: the catalogue entry, and the tool itself once it is built.</summary>
public sealed class ToolEntry(ToolInfo info, ITool? tool) : Observable
{
    public ToolInfo Info { get; } = info;
    public ITool? Tool { get; } = tool;
    public bool IsBuilt => Tool is not null;
    public bool IsOpen => View is not null;

    /// <summary>The tool's page while it is open. It stays alive when another row is selected.</summary>
    public object? View { get; private set; }

    /// <summary>Why the tool could not start or open, in words for the person.</summary>
    public string? Problem { get; private set; }

    public Exception? Open()
    {
        if (Tool is null || IsOpen) return null;
        try
        {
            View = Tool.CreateView();
            Problem = null;
            return null;
        }
        catch (Exception error)
        {
            Fail($"{Info.Name} could not open: {error.Message}");
            return error;
        }
        finally { RaiseState(); }
    }

    public void Close()
    {
        View = null;
        RaiseState();
    }

    public void Fail(string problem)
    {
        View = null;
        Problem = problem;
        RaiseState();
    }

    private void RaiseState()
    {
        Raise(nameof(View));
        Raise(nameof(IsOpen));
        Raise(nameof(Problem));
    }
}

/// <summary>The menu's behaviour, without any UI: filtering, selection and stepping.</summary>
public sealed class MenuModel : Observable
{
    private readonly ToolEntry[] _all;
    private ToolEntry? _selected;
    private string _query = "";

    public MenuModel(IEnumerable<ITool> tools)
    {
        var byId = tools.ToDictionary(t => t.Id);
        _all = [.. ToolCatalog.All.Select(info => new ToolEntry(info, byId.GetValueOrDefault(info.Id)))];
        Visible = new ObservableCollection<ToolEntry>(_all);
        _selected = _all[0];
    }

    public IReadOnlyList<ToolEntry> All => _all;
    public ObservableCollection<ToolEntry> Visible { get; }
    public string Summary => $"{_all.Count(e => e.IsBuilt)} of {_all.Length} tools built";
    public bool HasNoMatches => Visible.Count == 0;

    public ToolEntry? Selected
    {
        get => _selected;
        set
        {
            // The list control writes null while rows are being filtered. Keep the current page then.
            if (value is null || value == _selected) return;
            _selected = value;
            Raise();
        }
    }

    public string Query
    {
        get => _query;
        set
        {
            if (_query == value) return;
            _query = value;
            Raise();

            var matches = _all.Where(e => e.Info.Matches(value)).ToArray();
            Visible.Clear();
            foreach (var entry in matches) Visible.Add(entry);
            Raise(nameof(HasNoMatches));

            if (matches.Length > 0 && !matches.Contains(_selected)) _selected = matches[0];
            Raise(nameof(Selected));
        }
    }

    /// <summary>Moves the selection by a number of rows and stops at either end.</summary>
    public void Move(int rows)
    {
        if (Visible.Count == 0) return;
        var index = _selected is null ? -1 : Visible.IndexOf(_selected);
        Selected = Visible[Math.Clamp(index + rows, 0, Visible.Count - 1)];
    }
}
