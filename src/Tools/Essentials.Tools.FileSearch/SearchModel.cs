using System.Windows.Threading;
using Essentials.Core;
using Essentials.FileIndex;

namespace Essentials.Tools.FileSearch;

public sealed record Choice(string Name, string Filter);

/// <summary>One search box with its filters and results. Lives on the UI thread and searches off it.</summary>
public sealed class SearchModel : Observable
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(2);

    private readonly FileSearchTool _tool;
    private readonly DispatcherTimer _refresh;
    private CancellationTokenSource? _running;
    private bool _indexChanged;
    private string _text = "";
    private FileType _type = FileTypes.Everything;
    private Choice _size = Sizes[0];
    private Choice _date = Dates[0];
    private SortBy _sort;
    private bool _descending;

    public SearchModel(FileSearchTool tool)
    {
        _tool = tool;
        _refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = RefreshEvery };
        _refresh.Tick += (_, _) => { if (_indexChanged) { UpdateStatus(); Run(); } };
    }

    public static IReadOnlyList<FileType> Types => FileTypes.All;
    public static IReadOnlyList<Choice> Sizes { get; } =
        [new("Any size", ""), new("Over 1 MB", "size:>=1mb"), new("Over 10 MB", "size:>=10mb"), new("Over 100 MB", "size:>=100mb"), new("Over 1 GB", "size:>=1gb"), new("Under 1 MB", "size:<1mb")];
    public static IReadOnlyList<Choice> Dates { get; } =
        [new("Any date", ""), new("Today", "date:today"), new("Past week", "date:week"), new("Past month", "date:month"), new("Past year", "date:year")];

    public string Text { get => _text; set { if (_text == value) return; _text = value; Raise(); Run(); } }
    public FileType Type { get => _type; set { if (value is null || _type == value) return; _type = value; Raise(); Run(); } }
    public Choice Size { get => _size; set { _size = value; Raise(); Run(); } }
    public Choice Date { get => _date; set { _date = value; Raise(); Run(); } }

    public IReadOnlyList<ResultRow> Rows { get; private set; } = [];
    public string Summary { get; private set; } = "";
    public string? Problem { get; private set; }
    public string Status { get; private set; } = "";
    public bool IsScanning { get; private set; }

    /// <summary>Nothing was typed or chosen, so the page shows how to search instead of a million files.</summary>
    public bool IsBlank => _text.Trim().Length == 0 && _type == FileTypes.Everything && _size == Sizes[0] && _date == Dates[0];
    public bool HasNoMatches { get; private set; }

    public string NameHeader => Header("Name", SortBy.Name);
    public string FolderHeader => Header("Folder", SortBy.Folder);
    public string SizeHeader => Header("Size", SortBy.Size);
    public string ModifiedHeader => Header("Modified", SortBy.Modified);

    public void Resume()
    {
        _tool.Index.Changed -= OnIndexChanged;
        _tool.Index.Changed += OnIndexChanged;
        _refresh.Start();
        UpdateStatus();
        Run();
    }

    public void Pause()
    {
        _tool.Index.Changed -= OnIndexChanged;
        _refresh.Stop();
        _running?.Cancel();
    }

    /// <summary>First click sorts the useful way round, the second turns it, the third goes back to best match.</summary>
    public void SortByColumn(SortBy column)
    {
        var useful = column is SortBy.Size or SortBy.Modified;
        if (_sort != column) (_sort, _descending) = (column, useful);
        else if (_descending == useful) _descending = !useful;
        else (_sort, _descending) = (SortBy.BestMatch, false);
        Raise(nameof(NameHeader));
        Raise(nameof(FolderHeader));
        Raise(nameof(SizeHeader));
        Raise(nameof(ModifiedHeader));
        Run();
    }

    public async void Run()
    {
        _running?.Cancel();
        _indexChanged = false;
        Raise(nameof(IsBlank));
        if (IsBlank)
        {
            Show([], "", null, false);
            return;
        }

        var stop = _running = new CancellationTokenSource();
        var text = $"{_text} {_size.Filter} {_date.Filter}";
        // An open quote would swallow the filters behind it.
        if (_text.Count(c => c == '"') % 2 == 1) text = $"{_text}\" {_size.Filter} {_date.Filter}";
        var options = new SearchOptions { Type = _type, Sort = _sort, Descending = _descending, IncludeHidden = _tool.Settings.ShowHidden };
        try
        {
            var (rows, total, problem) = await Task.Run(() =>
            {
                var query = Query.Parse(text, DateTime.Now);
                var result = _tool.Index.Search(query, options, stop.Token);
                return (result.Items.Select(i => new ResultRow(i, query.Highlights(i.Name))).ToArray(), result.Total, query.Problem);
            }, stop.Token);
            if (stop.IsCancellationRequested) return;

            // Leave the list alone when nothing in it changed, so it does not flicker or lose its place.
            var same = rows.Length == Rows.Count && rows.Zip(Rows).All(pair => pair.First.Item == pair.Second.Item && pair.First.Highlights.SequenceEqual(pair.Second.Highlights));
            var summary = Display.Count(total, "result", "results");
            if (total > rows.Length) summary += $". Showing the first {rows.Length:N0}. Type more to narrow it down.";
            Show(same ? Rows : rows, summary, problem, total == 0);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            _tool.Log("A search failed", error);
            Show([], "", "That search did not work. The log has the details.", false);
        }
    }

    private void Show(IReadOnlyList<ResultRow> rows, string summary, string? problem, bool noMatches)
    {
        if (!ReferenceEquals(rows, Rows)) { Rows = rows; Raise(nameof(Rows)); }
        Summary = summary;
        Problem = problem;
        HasNoMatches = noMatches;
        Raise(nameof(Summary));
        Raise(nameof(Problem));
        Raise(nameof(HasNoMatches));
    }

    private void OnIndexChanged() => _indexChanged = true;

    private void UpdateStatus()
    {
        var sessions = _tool.Index.Sessions;
        var items = sessions.Where(s => s.State != DriveState.Offline).Sum(s => s.Index?.Count ?? 0);
        var scanning = sessions.Where(s => s.IsScanning || s.State == DriveState.Scanning).Select(s => s.Root.TrimEnd('\\')).ToArray();
        IsScanning = scanning.Length > 0;
        Status = sessions.Count == 0 ? "No drives chosen"
            : IsScanning ? $"Scanning {string.Join(" and ", scanning)}. {Display.Count(items, "item", "items")} so far"
            : $"{Display.Count(items, "item", "items")} indexed";
        Raise(nameof(Status));
        Raise(nameof(IsScanning));
    }

    private string Header(string name, SortBy column) => _sort != column ? name : name + (_descending ? " ↓" : " ↑");
}
