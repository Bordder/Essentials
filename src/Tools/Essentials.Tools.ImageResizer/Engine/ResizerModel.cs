using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Essentials.Core;

namespace Essentials.ImageResizer;

/// <summary>One row of the size list.</summary>
public sealed class SizeChoice(SizePreset preset, bool isCustom) : Observable
{
    public SizePreset Preset { get; private set; } = preset;
    public bool IsCustom => isCustom;
    public string Name => Preset.Name;
    public string Detail => isCustom ? "Type your own" : Preset.Describe() + Preset.Fit switch
    {
        FitMode.Fill => ", cut to fit",
        FitMode.Stretch => ", stretched",
        _ => "",
    };

    public void Change(SizePreset preset) => Preset = preset;
}

/// <summary>The behaviour behind both the tool's page and the right-click window, without any UI.</summary>
public sealed class ResizerModel : Observable
{
    private readonly ResizerSettings _settings;
    private readonly Action _save;
    private readonly PictureResizer _resizer;
    private SizeChoice _selected;
    private string _customWidth, _customHeight;
    private CancellationTokenSource? _stop;

    public ResizerModel(ResizerSettings settings, Action save, PictureResizer resizer)
    {
        (_settings, _save, _resizer) = (settings, save, resizer);
        settings.Options ??= new();
        settings.Custom ??= new("Custom", 1600, 0);
        settings.Sizes = [.. (settings.Sizes ?? []).Where(size => size?.Name is not null && size.Problem() is null)];

        Custom = new SizeChoice(settings.Custom, true);
        (_customWidth, _customHeight) = (Text(settings.Custom.Width), Text(settings.Custom.Height));
        Sizes = [.. settings.Sizes.Select(size => new SizeChoice(size, false)), Custom];
        _selected = Sizes.FirstOrDefault(size => !size.IsCustom && size.Name == settings.Selected) ?? Custom;
    }

    public ObservableCollection<PictureRow> Files { get; } = [];
    public ObservableCollection<SizeChoice> Sizes { get; }
    public SizeChoice Custom { get; }

    public SizeChoice Selected
    {
        get => _selected;
        set
        {
            // List controls write null while their rows change.
            if (value is null || value == _selected) return;
            _selected = value;
            _settings.Selected = value.IsCustom ? "" : value.Name;
            Changed();
            Raise(nameof(IsCustom));
        }
    }

    // ---- The custom size ----

    public bool IsCustom => _selected.IsCustom;
    public string CustomWidth { get => _customWidth; set { _customWidth = value; CustomChanged(); } }
    public string CustomHeight { get => _customHeight; set { _customHeight = value; CustomChanged(); } }
    public SizeUnit CustomUnit { get => Custom.Preset.Unit; set => CustomChanged(Custom.Preset with { Unit = value }); }
    public FitMode CustomFit { get => Custom.Preset.Fit; set => CustomChanged(Custom.Preset with { Fit = value }); }

    /// <summary>Adds the custom size to the list. A name that exists already is updated instead.</summary>
    public void KeepCustom(string name)
    {
        if (CustomProblem() is not null) return;
        name = name.Trim();
        var kept = Custom.Preset with { Name = name.Length > 0 ? name : Custom.Preset.Describe() };
        var choice = new SizeChoice(kept, false);
        var index = Sizes.ToList().FindIndex(size => !size.IsCustom && size.Name.Equals(kept.Name, StringComparison.CurrentCultureIgnoreCase));
        if (index >= 0) Sizes[index] = choice;
        else Sizes.Insert(Sizes.Count - 1, choice);
        StoreSizes();
        Selected = choice;
    }

    public void Remove(SizeChoice size)
    {
        if (size.IsCustom) return;
        if (size == _selected) Selected = Sizes.First(other => other != size);
        Sizes.Remove(size);
        StoreSizes();
        _save();
    }

    // ---- Options ----

    private ResizeOptions Options => _settings.Options;

    public SaveMode Save { get => Options.Save; set => Set(Options with { Save = value }); }
    public string Folder { get => Options.Folder; set => Set(Options with { Folder = value }); }
    public string NamePattern { get => Options.NamePattern; set => Set(Options with { NamePattern = value }); }
    public OutputFormat Format { get => Options.Format; set => Set(Options with { Format = value }); }
    public int Quality { get => Options.Quality; set => Set(Options with { Quality = value }); }
    public bool OnlyShrink { get => Options.OnlyShrink; set => Set(Options with { OnlyShrink = value }); }
    public bool TurnForPortrait { get => Options.TurnForPortrait; set => Set(Options with { TurnForPortrait = value }); }
    public bool RemoveDetails { get => Options.RemoveDetails; set => Set(Options with { RemoveDetails = value }); }
    public bool KeepDate { get => Options.KeepDate; set => Set(Options with { KeepDate = value }); }

    public bool IsReplacing => Save == SaveMode.Replace;
    public bool NeedsName => Save != SaveMode.Replace;
    public bool NeedsFolder => Save == SaveMode.Folder;
    public bool NeedsQuality => Format != OutputFormat.Png;

    // ---- Running ----

    public bool IsAdding { get; private set; }
    public bool IsRunning => _stop is not null;
    public bool IsIdle => !IsRunning;
    public bool HasFiles => Files.Count > 0;
    public bool CanStart => HasFiles && !IsRunning && !IsAdding && Problem is null;
    public string StartText => Files.Count == 0 ? "Resize" : $"Resize {Count(Files.Count)}";
    public double Progress { get; private set; }
    public string Summary { get; private set; } = "";
    public string? FirstOutput { get; private set; }

    /// <summary>True after a run in which every picture was resized without anything to mention.</summary>
    public bool AllWell { get; private set; }

    /// <summary>What has to be fixed before the button works, in words for the person.</summary>
    public string? Problem =>
        (IsCustom ? CustomProblem() : null)
        ?? (NeedsName ? FileNames.PatternProblem(NamePattern) : null)
        ?? (NeedsFolder && !Path.IsPathFullyQualified(Folder) ? "Choose a folder to save in." : null);

    public bool HasProblem => Problem is not null;
    public bool HasSummary => Summary.Length > 0;
    public bool HasOutput => FirstOutput is not null;

    public async Task AddAsync(IEnumerable<string> paths)
    {
        if (IsRunning) return;
        IsAdding = true;
        RaiseState();
        try
        {
            var known = Files.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var wanted = paths.ToArray();
            var found = await Task.Run(() => PictureFiles.Expand(wanted));
            var rows = found.Where(known.Add).Select(path => new PictureRow(path)).ToList();
            foreach (var row in rows)
            {
                row.Preview(null, Options);
                Files.Add(row);
            }
            Summary = found.Count == 0 ? "None of those are pictures this tool can read." : "";
            FirstOutput = null;
            AllWell = false;
            await Task.Run(() => rows.ForEach(row => row.Measure()));
            Preview();
        }
        finally
        {
            IsAdding = false;
            RaiseState();
        }
    }

    public void RemoveFile(PictureRow row)
    {
        if (IsRunning) return;
        Files.Remove(row);
        RaiseState();
    }

    public void Clear()
    {
        if (IsRunning) return;
        Files.Clear();
        (Summary, FirstOutput, AllWell) = ("", null, false);
        RaiseState();
    }

    public void Stop() => _stop?.Cancel();

    public async Task StartAsync()
    {
        if (!CanStart) return;
        using var busy = Work.Begin("Image Resizer is resizing pictures");
        using var stop = _stop = new CancellationTokenSource();
        var rows = Files.ToArray();
        (Progress, Summary, FirstOutput, AllWell) = (0, "", null, false);
        RaiseState();

        IReadOnlyList<ResizeResult> results;
        try
        {
            var finished = 0;
            // Progress brings the reports back to the UI thread.
            IProgress<ResizeResult> report = new Progress<ResizeResult>(_ =>
            {
                if (!IsRunning) return;
                Progress = 100.0 * ++finished / rows.Length;
                Summary = $"{finished} of {rows.Length}";
                Raise(nameof(Progress));
                Raise(nameof(Summary));
                Raise(nameof(HasSummary));
            });
            var (preset, options) = (Selected.Preset, Options);
            results = await Task.Run(() => _resizer.ResizeAllAsync([.. rows.Select(row => row.Path)], preset, options, report.Report, stop.Token));
        }
        finally { _stop = null; }

        for (var i = 0; i < rows.Length; i++) rows[i].Finish(results[i], Save == SaveMode.Replace);
        Progress = 100;
        FirstOutput = results.FirstOrDefault(result => result.Output is not null)?.Output;
        AllWell = results.All(result => result is { Status: ResizeStatus.Done, Message: "" });
        Summary = Describe(results);
        // A right-click run uses the save choice from last time, so say plainly where the originals went.
        if (IsReplacing && FirstOutput is not null && !results.Any(result => result is { Status: ResizeStatus.Done, Message.Length: > 0 }))
            Summary += results.Count(result => result.Status == ResizeStatus.Done) == 1 ? " The original is in the Recycle Bin." : " The originals are in the Recycle Bin.";
        RaiseState();
    }

    private static string Describe(IReadOnlyList<ResizeResult> results)
    {
        var done = results.Where(result => result.Status == ResizeStatus.Done).ToArray();
        var parts = new List<string> { $"{done.Length} resized" };
        if (results.Count(result => result.Status == ResizeStatus.Skipped) is > 0 and var skipped) parts.Add($"{skipped} left alone");
        if (results.Count(result => result.Status == ResizeStatus.Failed) is > 0 and var failed) parts.Add($"{failed} failed");
        var sizes = done.Length == 0 ? "" : $" {PictureRow.Size(done.Sum(r => r.BytesBefore))} became {PictureRow.Size(done.Sum(r => r.BytesAfter))}.";
        return string.Join(", ", parts) + "." + sizes;
    }

    private static string Count(int pictures) => pictures == 1 ? "1 picture" : $"{pictures} pictures";
    private static string Text(int side) => side == 0 ? "" : side.ToString();

    private string? CustomProblem() =>
        Side(_customWidth) is null || Side(_customHeight) is null ? "Sizes are whole numbers." : Custom.Preset.Problem();

    private static int? Side(string text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : int.TryParse(text, out var side) ? side : null;

    private void CustomChanged(SizePreset? changed = null, [CallerMemberName] string? name = null)
    {
        Custom.Change((changed ?? Custom.Preset) with { Width = Side(_customWidth) ?? 0, Height = Side(_customHeight) ?? 0 });
        if (CustomProblem() is null) _settings.Custom = Custom.Preset;
        Changed(name);
    }

    private void Set(ResizeOptions options, [CallerMemberName] string? name = null)
    {
        if (options == Options) return;
        _settings.Options = options;
        Changed(name);
        Raise(nameof(IsReplacing));
        Raise(nameof(NeedsName));
        Raise(nameof(NeedsFolder));
        Raise(nameof(NeedsQuality));
    }

    private void Changed([CallerMemberName] string? name = null)
    {
        _save();
        Raise(name);
        Preview();
        RaiseState();
    }

    private void StoreSizes() => _settings.Sizes = [.. Sizes.Where(size => !size.IsCustom).Select(size => size.Preset)];

    private void Preview()
    {
        if (IsRunning) return;
        var usable = IsCustom && CustomProblem() is not null ? null : Selected.Preset;
        foreach (var file in Files) file.Preview(usable, Options);
    }

    private void RaiseState()
    {
        Raise(nameof(IsAdding));
        Raise(nameof(IsRunning));
        Raise(nameof(IsIdle));
        Raise(nameof(HasFiles));
        Raise(nameof(CanStart));
        Raise(nameof(StartText));
        Raise(nameof(Progress));
        Raise(nameof(Summary));
        Raise(nameof(FirstOutput));
        Raise(nameof(AllWell));
        Raise(nameof(Problem));
        Raise(nameof(HasProblem));
        Raise(nameof(HasSummary));
        Raise(nameof(HasOutput));
    }
}
