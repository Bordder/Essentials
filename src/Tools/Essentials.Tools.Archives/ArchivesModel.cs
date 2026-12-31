using System.Collections.ObjectModel;
using System.Diagnostics;
using Essentials.Core;
using Essentials.Tools.Archives.Engine;

namespace Essentials.Tools.Archives;

public enum Page { Home, Browse, Compress }

public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>Everything the page shows. It outlives the page, so closing the tool doesn't stop a running job.</summary>
public sealed class ArchivesModel : Observable
{
    // Windows runs these when opened. They have to be extracted first, so opening one is always a clear decision.
    private static readonly HashSet<string> Runs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".scr", ".pif", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msi", ".msp",
        ".msix", ".appx", ".appinstaller", ".lnk", ".url", ".reg", ".cpl", ".jar", ".chm", ".scf", ".inf", ".dll", ".application", ".iso", ".img",
        ".vhd", ".vhdx", ".settingcontent-ms", ".library-ms", ".search-ms", ".py", ".pyw", ".ahk", ".gadget", ".msc", ".xll",
    };

    /// <summary>File endings that get "Extract here" in Explorer and show in the file picker.</summary>
    public static readonly string[] ArchiveEndings =
    [
        ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".tbz2", ".xz", ".txz", ".zst", ".tzst", ".lzma", ".z", ".cab", ".iso",
        ".arj", ".lzh", ".lha", ".wim", ".cpio", ".rpm", ".deb", ".001", ".zipx",
    ];

    private readonly SettingsStore _store;
    private readonly ArchivesSettings _settings;
    private readonly string _viewFolder = Path.Combine(Path.GetTempPath(), "essentials-archive-view");
    private readonly Action<string, Exception?> _log;
    private Dictionary<string, List<ArchiveRow>> _tree = [];
    private string? _password;
    private bool _isInner;

    public ArchivesModel(SettingsStore store, Action<string, Exception?> log)
    {
        _store = store;
        _log = log;
        _settings = store.Load<ArchivesSettings>();
        ClearViewed();
    }

    /// <summary>Set by the page: asks for a password and returns null when cancelled.</summary>
    public Func<string, bool, string?> AskPassword { get; set; } = (_, _) => null;

    public Page Page { get; private set => Set(ref field, value); }
    public Job? Job { get; private set { Set(ref field, value); Changed(nameof(IsBusy)); } }
    public bool IsBusy => Job is not null;

    // ---- The message strip ----

    public string? Notice { get; private set => Set(ref field, value); }
    public bool NoticeIsProblem { get; private set => Set(ref field, value); }
    public IReadOnlyList<string> NoticeDetails { get; private set => Set(ref field, value); } = [];
    public string? NoticePath { get; private set => Set(ref field, value); }

    public void Say(string? text, bool problem = false, IReadOnlyList<string>? details = null, string? path = null)
    {
        NoticeIsProblem = problem;
        NoticeDetails = details ?? [];
        NoticePath = path;
        Notice = text;
    }

    private async Task Guard(string what, Func<Task> action)
    {
        if (IsBusy) return;
        Say(null);
        try { await action(); }
        catch (Exception error)
        {
            _log(what, error);
            Say(Job.Explain(error), problem: true);
        }
    }

    private Task<T?> Run<T>(string title, string archive, Func<string?, JobProgress, CancellationToken, T> work, string? password = null) where T : class
        => Essentials.Tools.Archives.Job.Run(title, job => Job = job, wrong => Task.FromResult(AskPassword(Path.GetFileName(archive), wrong)),
            (given, progress, cancel) =>
            {
                var result = work(given, progress, cancel);
                _password = given;
                return result;
            }, password);

    // ---- Home ----

    public IReadOnlyList<string> Recent => [.. _settings.Recent.Where(File.Exists)];

    public void GoHome()
    {
        if (IsBusy) return;
        CloseArchive();
        Say(null);
        Page = Page.Home;
        Changed(nameof(Recent));
    }

    public void ForgetRecent()
    {
        _settings.Recent.Clear();
        Save();
        Changed(nameof(Recent));
    }

    /// <summary>Works out what the person means by the files they dropped.</summary>
    public Task Drop(IReadOnlyList<string> paths)
    {
        if (IsBusy || paths.Count == 0) return Task.CompletedTask;
        if (Page == Page.Compress) { AddSources(paths); return Task.CompletedTask; }
        if (Page == Page.Browse && CanChange) return Add(paths);
        if (paths.Count == 1 && LooksLikeArchive(paths[0])) return OpenArchive(paths[0]);
        StartCompress(paths);
        return Task.CompletedTask;
    }

    public static bool LooksLikeArchive(string path)
        => File.Exists(path) && ArchiveEndings.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // ---- Browsing ----

    public ArchiveFile? Archive { get; private set; }
    public string ArchiveName => Archive is null ? "" : Path.GetFileName(Archive.FilePath);
    public bool CanChange => Archive?.CanChange == true && !_isInner;

    public string ArchiveSummary
    {
        get
        {
            if (Archive is not { } archive) return "";
            var files = archive.Entries.Count(e => !e.IsFolder);
            var text = $"{archive.FormatName}, {files:N0} {(files == 1 ? "file" : "files")}, {Sizes.Format(archive.PackedSize)}";
            if (archive.TotalSize > 0) text += $", {Sizes.Format(archive.TotalSize)} when extracted";
            return archive.IsEncrypted ? text + ", password protected" : text;
        }
    }

    public string CurrentFolder { get; private set => Set(ref field, value); } = "";
    public IReadOnlyList<ArchiveRow> Rows { get; private set => Set(ref field, value); } = [];
    public string RowsEmptyText => Filter.Length > 0 ? "Nothing in this archive matches that." : "This folder is empty.";
    public string SortBy { get; private set; } = "Name";
    public bool SortDown { get; private set; }

    public IReadOnlyList<Crumb> Crumbs
    {
        get
        {
            var crumbs = new List<Crumb> { new(ArchiveName, "") };
            var path = "";
            foreach (var part in CurrentFolder.Split('/', StringSplitOptions.RemoveEmptyEntries))
                crumbs.Add(new Crumb(part, path = path.Length == 0 ? part : $"{path}/{part}"));
            return crumbs;
        }
    }

    public sealed record Crumb(string Text, string Path);

    public string Filter { get; set { if (Set(ref field, value)) Refresh(); } } = "";

    public string Destination { get; set => Set(ref field, value); } = "";

    public IReadOnlyList<Choice<Clash>> Clashes { get; } =
        [new(Clash.KeepBoth, "Keep both"), new(Clash.Replace, "Replace"), new(Clash.Skip, "Skip")];

    public Choice<Clash> WhenExists
    {
        get => Clashes.First(c => c.Value == _settings.WhenExists);
        set { _settings.WhenExists = value.Value; Save(); }
    }

    public bool TidyFolder { get => _settings.TidyFolder; set { _settings.TidyFolder = value; Save(); } }
    public bool ShowWhenDone { get => _settings.ShowWhenDone; set { _settings.ShowWhenDone = value; Save(); } }

    public Task OpenArchive(string path) => Guard($"Open {Path.GetExtension(path)}", () => OpenCore(path, Path.GetDirectoryName(Path.GetFullPath(path))!, isInner: false));

    private async Task OpenCore(string path, string destination, bool isInner)
    {
        var opened = await Run("Opening", path, (password, progress, cancel) =>
        {
            var archive = ArchiveFile.Open(path, password, progress, cancel);
            return Tuple.Create(archive, ArchiveRow.BuildTree(archive.Entries));
        });
        if (opened is null) return;
        CloseArchive();
        (Archive, _tree) = opened;
        _isInner = isInner;
        Destination = destination;
        Page = Page.Browse;
        Open("");
        Changed("");
        if (Archive.Warning is not null) Say(Archive.Warning, problem: true);
        if (isInner) return;
        _settings.Recent.RemoveAll(r => r.Equals(Archive.FilePath, StringComparison.OrdinalIgnoreCase));
        _settings.Recent.Insert(0, Archive.FilePath);
        if (_settings.Recent.Count > 5) _settings.Recent.RemoveRange(5, _settings.Recent.Count - 5);
        Save();
    }

    private void CloseArchive()
    {
        Archive?.Dispose();
        Archive = null;
        _tree = [];
        Rows = [];
        _password = null;
        Filter = "";
        CurrentFolder = "";
    }

    public void Open(string folder)
    {
        CurrentFolder = _tree.ContainsKey(folder) ? folder : "";
        if (Filter.Length > 0) Filter = "";
        else Refresh();
        Changed(nameof(Crumbs));
    }

    public void GoUp()
    {
        if (CurrentFolder.Length > 0) Open(CurrentFolder.Contains('/') ? CurrentFolder[..CurrentFolder.LastIndexOf('/')] : "");
    }

    public void Sort(string by)
    {
        SortDown = by == SortBy && !SortDown;
        SortBy = by;
        Refresh();
    }

    private void Refresh()
    {
        var words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<ArchiveRow> rows = words.Length > 0
            ? _tree.Values.SelectMany(r => r).Where(r => words.All(w => r.Path.Contains(w, StringComparison.OrdinalIgnoreCase)))
            : _tree.GetValueOrDefault(CurrentFolder) ?? [];

        var names = StringComparer.CurrentCultureIgnoreCase;
        var ordered = rows.OrderByDescending(r => r.IsFolder);
        ordered = (SortBy, SortDown) switch
        {
            ("Size", false) => ordered.ThenBy(r => r.Size), ("Size", true) => ordered.ThenByDescending(r => r.Size),
            ("Changed", false) => ordered.ThenBy(r => r.Modified), ("Changed", true) => ordered.ThenByDescending(r => r.Modified),
            ("Type", false) => ordered.ThenBy(r => r.Type, names), ("Type", true) => ordered.ThenByDescending(r => r.Type, names),
            (_, true) => ordered.ThenByDescending(r => r.Name, names),
            _ => ordered,
        };
        Rows = [.. ordered.ThenBy(r => r.Name, names)];
        Changed(nameof(RowsEmptyText));
    }

    private List<ArchiveEntry> EntriesFor(IReadOnlyList<ArchiveRow> rows)
    {
        var folders = rows.Where(r => r.IsFolder).Select(r => r.Path).ToList();
        var files = rows.Where(r => r.Entry is not null).Select(r => r.Entry!.Index).ToHashSet();
        return [.. Archive!.Entries.Where(e => files.Contains(e.Index) || folders.Any(f => e.IsInside(f) || e.Path.Equals(f, StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>Extracts the chosen rows, or everything when there are none.</summary>
    public Task Extract(IReadOnlyList<ArchiveRow> rows) => Guard("Extract", async () =>
    {
        var archive = Archive!;
        if (string.IsNullOrWhiteSpace(Destination) || !Path.IsPathFullyQualified(Destination.Trim())) throw new ArchiveException("Choose a full folder path to extract to, such as C:\\Games.");
        var destination = Destination.Trim();
        var only = rows.Count == 0 ? null : EntriesFor(rows);
        var prefix = rows.Count == 0 || Filter.Length > 0 ? "" : CurrentFolder;
        var options = new ExtractOptions { TidyFolder = TidyFolder, WhenExists = _settings.WhenExists };
        var result = await Run("Extracting", archive.FilePath,
            (password, progress, cancel) => ExtractJob.Run(archive, destination, options, password, progress, cancel, only, prefix), _password);
        if (result is null) return;
        Report(result, destination);
        if (ShowWhenDone && result.Created.Count > 0) Shell.Show(result.Created[0]);
    });

    private void Report(ExtractResult result, string destination)
    {
        var links = result.SkippedLinks == 0 ? "" : $" {Count(result.SkippedLinks, "link")} left out, because links can point anywhere on your PC.";
        var path = result.Created.FirstOrDefault() ?? destination;
        if (result.Problems.Count > 0)
            Say($"{Count(result.Problems.Count, "file")} couldn't be extracted. The other {result.Files:N0} are fine.{links}", true, result.Problems, path);
        else if (result.Files == 0) Say(result.Created.Count > 0 ? $"Extracted an empty folder.{links}" : $"There was nothing to extract.{links}", path: path);
        else Say($"Extracted {Count(result.Files, "file")} ({Sizes.Format(result.Bytes)}).{links}", path: path);
    }

    private static string Count(int number, string thing) => $"{number:N0} {thing}{(number == 1 ? "" : "s")}";

    public Task Test() => Guard("Test", async () =>
    {
        var archive = Archive!;
        var result = await Run("Checking every file", archive.FilePath, archive.Test, _password);
        if (result is null) return;
        if (result.Problems.Count == 0 && archive.Warning is null) Say($"All {Count(result.Files, "file")} are intact.");
        else Say(archive.Warning ?? $"{Count(result.Problems.Count, "file")} in this archive {(result.Problems.Count == 1 ? "is" : "are")} damaged.", true, result.Problems);
    });

    /// <summary>Opens a folder, an archive inside this one, or a file in its usual app.</summary>
    public Task OpenRow(ArchiveRow row)
    {
        if (row.IsFolder) { Open(row.Path); return Task.CompletedTask; }
        return Guard("Open file", async () =>
        {
            var isArchive = ArchiveEndings.Contains(Path.GetExtension(row.Name), StringComparer.OrdinalIgnoreCase);
            if (!isArchive && Runs.Contains(Path.GetExtension(row.Name)))
            {
                Say($"{row.Name} is a program or a file that can run one. Extract it first, and only open it if you trust where it came from.", true);
                return;
            }
            var archive = Archive!;
            var destination = Destination;
            var folder = Path.Combine(_viewFolder, Guid.NewGuid().ToString("N")[..8]);
            var result = await Run("Opening " + row.Name, archive.FilePath,
                (password, progress, cancel) => ExtractJob.Run(archive, folder, new(), password, progress, cancel, [row.Entry!], row.Folder), _password);
            if (result is null) return;
            if (result.Created.Count == 0) throw new ArchiveException(result.Problems.FirstOrDefault() ?? "That is a link, so there is nothing to open.");
            if (isArchive) await OpenCore(result.Created[0], destination, isInner: true);
            else
            {
                File.SetAttributes(result.Created[0], FileAttributes.ReadOnly); // changes here would be lost
                Shell.OpenFile(result.Created[0]);
            }
        });
    }

    public Task Add(IReadOnlyList<string> paths) => Change("Adding files", paths, []);

    public Task Delete(IReadOnlyList<ArchiveRow> rows) => Change("Deleting from the archive", [], rows);

    private Task Change(string title, IReadOnlyList<string> add, IReadOnlyList<ArchiveRow> remove) => Guard(title, async () =>
    {
        var archive = Archive!;
        var folder = Filter.Length > 0 ? "" : CurrentFolder;
        var entries = EntriesFor(remove);
        if (archive.IsEncrypted && _password is null) _password = AskPassword(ArchiveName, false);
        if (archive.IsEncrypted && _password is null) return;
        var result = await Run(title, archive.FilePath, (password, progress, cancel) =>
        {
            // A wrong password would add files that the right one can't open.
            if (add.Count > 0 && password is not null) CheckPassword(archive, password, cancel);
            return ArchiveWriter.Change(archive, add, folder, entries, password, progress, cancel);
        }, _password);
        if (result is null) return;

        var (path, destination, given) = (archive.FilePath, Destination, _password);
        var opened = await Run("Opening", path, (password, progress, cancel) =>
        {
            var again = ArchiveFile.Open(path, password, progress, cancel);
            return Tuple.Create(again, ArchiveRow.BuildTree(again.Entries));
        }, given);
        if (opened is null) { GoHome(); return; }
        CloseArchive();
        (Archive, _tree) = opened;
        (_password, Destination) = (given, destination);
        Open(folder);
        Changed("");
        if (result.Problems.Count > 0) Say($"{Count(result.Problems.Count, "file")} couldn't be added.", true, result.Problems);
        else Say(add.Count > 0 ? $"Added {Count(result.Files, "file")}." : $"Deleted {Count(entries.Count(e => !e.IsFolder), "file")}.");
    });

    private static void CheckPassword(ArchiveFile archive, string password, CancellationToken cancel)
    {
        var smallest = archive.Entries.Where(e => e.IsEncrypted && e.Size > 0).MinBy(e => e.Size);
        if (smallest is null) return;
        var folder = Directory.CreateTempSubdirectory("essentials-");
        try { archive.ExtractTo(folder.FullName, [smallest], "", password, new JobProgress(), cancel); }
        finally { folder.Delete(recursive: true); }
    }

    // ---- Compressing ----

    public ObservableCollection<string> Sources { get; } = [];
    public string NewName { get; set => Set(ref field, value); } = "";
    public string NewFolder { get; set => Set(ref field, value); } = "";

    public IReadOnlyList<Choice<ArchiveKind>> Kinds { get; } =
        [new(ArchiveKind.Zip, "ZIP"), new(ArchiveKind.SevenZip, "7z"), new(ArchiveKind.TarGz, "TAR.GZ"), new(ArchiveKind.Tar, "TAR")];

    public Choice<ArchiveKind> Kind
    {
        get => Kinds.First(k => k.Value == _settings.Kind);
        set { if (value is null) return; _settings.Kind = value.Value; Save(); Changed(""); }
    }

    public string KindText => _settings.Kind switch
    {
        ArchiveKind.Zip => "Opens on every PC, phone and Mac without extra software.",
        ArchiveKind.SevenZip => "Smallest result. Windows 11 opens it; older PCs need an app such as this one.",
        ArchiveKind.TarGz => "Common on Linux and Mac. No password.",
        _ => "Bundles files without making them smaller. No password.",
    };

    public IReadOnlyList<Choice<Strength>> Strengths { get; } =
    [
        new(Strength.Store, "None, only bundle"), new(Strength.Fast, "Fast"), new(Strength.Normal, "Balanced"), new(Strength.Best, "Smallest, slow"),
    ];

    public Choice<Strength> Level
    {
        get => Strengths.First(s => s.Value == _settings.Strength);
        set { if (value is null) return; _settings.Strength = value.Value; Save(); Changed(); }
    }

    public bool HasStrength => _settings.Kind != ArchiveKind.Tar;
    public bool AllowsPassword => _settings.Kind is ArchiveKind.Zip or ArchiveKind.SevenZip;
    public bool AllowsHiddenNames => _settings.Kind == ArchiveKind.SevenZip;
    public bool HideNames { get; set => Set(ref field, value); } = true;

    public string PasswordText => _settings.Kind == ArchiveKind.Zip
        ? "Uses AES-256. File Explorer can't open ZIPs locked this way, so the other person needs 7-Zip, WinRAR or this app. File names stay visible."
        : "Uses AES-256. There is no way back in if you forget it.";

    public IReadOnlyList<Choice<long>> PartSizes { get; } =
    [
        new(0, "One file"), new(10L << 20, "10 MB parts"), new(25L << 20, "25 MB parts"), new(100L << 20, "100 MB parts"),
        new(500L << 20, "500 MB parts"), new(1L << 30, "1 GB parts"), new((4L << 30) - (1 << 20), "4 GB parts, for FAT32 USB sticks"),
    ];

    public Choice<long> PartSize { get => field ??= PartSizes[0]; set { if (Set(ref field, value)) Changed(nameof(IsSplit)); } }
    public bool IsSplit => PartSize.Value > 0;

    public void StartCompress(IReadOnlyList<string> paths)
    {
        if (IsBusy) return;
        CloseArchive();
        Say(null);
        Sources.Clear();
        NewName = NewFolder = "";
        AddSources(paths);
        Page = Page.Compress;
        Changed("");
    }

    public void AddSources(IReadOnlyList<string> paths)
    {
        foreach (var path in paths.Where(p => SafePath.Exists(p) && !Sources.Contains(p, StringComparer.OrdinalIgnoreCase))) Sources.Add(path);
        if (Sources.Count == 0) return;
        if (NewFolder.Length == 0) NewFolder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Sources[0])) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (NewName.Length == 0) NewName = SuggestName(Sources);
    }

    public static string SuggestName(IReadOnlyList<string> sources)
    {
        var first = Path.TrimEndingDirectorySeparator(sources[0]);
        var name = sources.Count > 1 ? Path.GetFileName(Path.GetDirectoryName(first)) : Directory.Exists(first) ? Path.GetFileName(first) : Path.GetFileNameWithoutExtension(first);
        return string.IsNullOrEmpty(name) ? "Archive" : name;
    }

    public Task Compress(string password, string repeated) => Guard("Compress", async () =>
    {
        if (Sources.Count == 0) throw new ArchiveException("Add at least one file or folder.");
        if (string.IsNullOrWhiteSpace(NewName)) throw new ArchiveException("Give the archive a name.");
        if (!Path.IsPathFullyQualified(NewFolder.Trim())) throw new ArchiveException("Choose a full folder path to save in, such as C:\\Backups.");
        if (AllowsPassword && password != repeated) throw new ArchiveException("The two passwords don't match.");
        var options = new CompressOptions
        {
            Kind = _settings.Kind,
            Strength = _settings.Strength,
            Password = AllowsPassword && password.Length > 0 ? password : null,
            HideNames = AllowsHiddenNames && HideNames,
            PartSize = PartSize.Value,
        };
        var (sources, folder, name) = (Sources.ToList(), NewFolder.Trim(), NewName.Trim());
        if (name.EndsWith(options.Extension, StringComparison.OrdinalIgnoreCase)) name = name[..^options.Extension.Length];
        var result = await Run("Compressing", name, (_, progress, cancel) => ArchiveWriter.Create(sources, folder, name, options, progress, cancel));
        if (result is null) return;
        Report(result);
        if (ShowWhenDone) Shell.Show(result.Created[0]);
    });

    private void Report(CompressResult result)
    {
        var saved = result.OriginalSize > 0 ? 100 - 100.0 * result.PackedSize / result.OriginalSize : 0;
        var text = $"Made {Path.GetFileName(result.Created[0])}{(result.Created.Count > 1 ? $" and {Count(result.Created.Count - 1, "more part")}" : "")}, {Sizes.Format(result.PackedSize)}";
        text += saved >= 1 ? $" ({saved:0}% smaller)." : _settings.Kind == ArchiveKind.Tar || _settings.Strength == Engine.Strength.Store ? "." : ". There was little to gain, which is normal for video, photos and other files that are already compressed.";
        if (result.SkippedLinks > 0) text += $" {Count(result.SkippedLinks, "link")} left out.";
        if (result.Problems.Count > 0) Say($"{text} {Count(result.Problems.Count, "file")} couldn't be read and {(result.Problems.Count == 1 ? "is" : "are")} not in it.", true, result.Problems, result.Created[0]);
        else Say(text, path: result.Created[0]);
    }

    // ---- Housekeeping ----

    private void Save()
    {
        try { _store.Save(_settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log("Could not save settings", error); }
    }

    public void Close()
    {
        Job?.Cancel();
        if (Job is null) CloseArchive();
        ClearViewed();
    }

    private void ClearViewed()
    {
        try
        {
            if (!Directory.Exists(_viewFolder)) return;
            foreach (var file in new DirectoryInfo(_viewFolder).EnumerateFiles("*", SearchOption.AllDirectories)) file.IsReadOnly = false;
            Directory.Delete(_viewFolder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } // still open somewhere; next start tries again
    }
}

internal static class Shell
{
    /// <summary>Opens the folder in Explorer with the item selected.</summary>
    public static void Show(string path)
    {
        if (SafePath.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
    }

    public static void OpenFile(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == 1155) { throw new ArchiveException("Windows has no app set for that kind of file."); }
        catch (System.ComponentModel.Win32Exception error) { throw new ArchiveException($"Windows couldn't open {Path.GetFileName(path)}. Extract it and open it from Explorer instead.", error); }
    }
}
