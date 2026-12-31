using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Essentials.Tools.Archives.Engine;

public enum ArchiveKind { Zip, SevenZip, TarGz, Tar }

public enum Strength { Store = 0, Fast = 1, Normal = 5, Best = 9 }

public sealed record CompressOptions
{
    public ArchiveKind Kind { get; init; } = ArchiveKind.Zip;
    public Strength Strength { get; init; } = Strength.Normal;
    public string? Password { get; init; }

    /// <summary>7z only: without the password, even the file names stay hidden.</summary>
    public bool HideNames { get; init; }

    /// <summary>Size of each part in bytes, or 0 for one file.</summary>
    public long PartSize { get; init; }

    public string Extension => Kind switch
    {
        ArchiveKind.Zip => ".zip", ArchiveKind.SevenZip => ".7z", ArchiveKind.TarGz => ".tar.gz", _ => ".tar",
    };

    public bool AllowsPassword => Kind is ArchiveKind.Zip or ArchiveKind.SevenZip;
}

public sealed class CompressResult
{
    /// <summary>The new archive, or every part of it.</summary>
    public IReadOnlyList<string> Created { get; internal set; } = [];
    public long OriginalSize { get; internal set; }
    public long PackedSize { get; internal set; }
    public int Files { get; internal set; }
    public List<string> Problems { get; } = [];
    public int SkippedLinks { get; internal set; }
}

/// <summary>One thing to put in an archive.</summary>
internal sealed record SourceItem(string FullPath, string Path, bool IsFolder, long Size, DateTime Modified, FileAttributes Attributes);

/// <summary>Makes new archives, and adds to or removes from existing ones.</summary>
public static class ArchiveWriter
{
    /// <summary>Writes the archive under a temporary name and only then gives it its real one. Never overwrites.</summary>
    public static CompressResult Create(IReadOnlyList<string> sources, string folder, string name, CompressOptions options,
        JobProgress progress, CancellationToken cancel)
    {
        if (options.Password is not null && !options.AllowsPassword) throw new ArchiveException("TAR files can't have a password. Choose ZIP or 7z.");
        CheckPassword(options.Password, options.Kind == ArchiveKind.Zip);
        folder = Path.GetFullPath(folder);
        name = SafePath.CleanName(name) + options.Extension;
        var result = new CompressResult();
        progress.File = "Counting files";
        var items = Scan(sources, "", result, cancel);
        if (items.Count == 0) throw new ArchiveException("There is nothing here to compress.");

        Directory.CreateDirectory(folder);
        var staging = StagingFolder.Create(folder);
        try
        {
            var errors = new CallbackErrors(cancel);
            var temporary = Path.Combine(staging, name);
            using (var output = options.PartSize > 0
                ? (Stream)SplitStream.CreateWrite(i => $"{temporary}.{i + 1:000}", options.PartSize)
                : new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            {
                Write(items, output, options, result, progress, errors);
            }

            var parts = Directory.GetFiles(staging).Order(StringComparer.Ordinal).ToList();
            result.PackedSize = parts.Sum(p => new FileInfo(p).Length);
            result.OriginalSize = items.Sum(i => i.Size);
            var single = options.PartSize == 0 || parts.Count == 1;
            var target = SafePath.Unique(Path.Combine(folder, name), isFolder: false,
                p => SafePath.Exists(p) || (!single && File.Exists(p + ".001")));
            var created = new List<string>();
            for (var i = 0; i < parts.Count; i++)
            {
                var final = single ? target : $"{target}.{i + 1:000}";
                File.Move(parts[i], final);
                created.Add(final);
            }
            result.Created = created;
            return result;
        }
        finally { StagingFolder.Delete(staging); }
    }

    internal static void CheckPassword(string? password, bool isZip)
    {
        if (isZip && password is not null && (password.Length > 99 || password.Any(c => c is < ' ' or > '~')))
            throw new ArchiveException("ZIP passwords can only use plain English letters, digits and symbols, up to 99 of them. 7z has no such limit.");
    }

    private static void Write(List<SourceItem> items, Stream output, CompressOptions options, CompressResult result, JobProgress progress, CallbackErrors errors)
    {
        var library = SevenZipLibrary.Instance;
        var archive = library.Create<IOutArchive>(library[options.Kind switch
        {
            ArchiveKind.Zip => "zip", ArchiveKind.SevenZip => "7z", _ => "tar",
        }]);
        try
        {
            if (options.Kind is ArchiveKind.Zip or ArchiveKind.SevenZip)
            {
                Configure(archive, options.Kind == ArchiveKind.Zip, options.Strength, options.Password, options.HideNames);
            }
            result.Files = items.Count(i => !i.IsFolder);
            var callback = new UpdateCallback([.. items.Select(i => new UpdateItem(null, i))], options.Password, progress, errors, result);
            if (options.Kind == ArchiveKind.TarGz)
            {
                var level = options.Strength switch
                {
                    Strength.Store => CompressionLevel.NoCompression, Strength.Fast => CompressionLevel.Fastest,
                    Strength.Best => CompressionLevel.SmallestSize, _ => CompressionLevel.Optimal,
                };
                using var gzip = new GZipStream(output, level, leaveOpen: true);
                Finish(archive.UpdateItems(new ForwardWriteAdapter(gzip, errors), (uint)items.Count, callback), callback, errors);
            }
            else Finish(archive.UpdateItems(new WriteAdapter(output, errors), (uint)items.Count, callback), callback, errors);
        }
        finally { SevenZipLibrary.Release(archive); }
    }

    private static void Finish(int result, UpdateCallback callback, CallbackErrors errors)
    {
        callback.CloseAll();
        errors.ThrowIfAny();
        SevenZipLibrary.Check(result);
    }

    internal static unsafe void Configure(object archive, bool isZip, Strength strength, string? password, bool hideNames)
    {
        var settings = new List<(string Name, Variant Value)> { ("x", Variant.From((uint)strength)) };
        if (isZip) settings.Add(("cu", Variant.From(true))); // names in UTF-8, so every language survives
        if (isZip && password is not null) settings.Add(("em", Variant.From("AES256"))); // the ZIP default can be cracked
        if (!isZip && password is not null) settings.Add(("he", Variant.From(hideNames)));

        var names = stackalloc char*[settings.Count];
        var values = stackalloc Variant[settings.Count];
        try
        {
            for (var i = 0; i < settings.Count; i++)
            {
                names[i] = (char*)Marshal.StringToHGlobalUni(settings[i].Name);
                values[i] = settings[i].Value;
            }
            SevenZipLibrary.Check(((ISetProperties)archive).SetProperties(names, values, (uint)settings.Count));
        }
        finally
        {
            for (var i = 0; i < settings.Count; i++)
            {
                Marshal.FreeHGlobal((nint)names[i]);
                values[i].Clear();
            }
        }
    }

    /// <summary>
    /// Changes an existing archive. The new version is written beside it and checked before it takes its place.
    /// On success <paramref name="archive"/> is closed, because Windows can't replace a file that is open.
    /// </summary>
    public static CompressResult Change(ArchiveFile archive, IReadOnlyList<string> add, string intoFolder, IReadOnlyCollection<ArchiveEntry> remove,
        string? password, JobProgress progress, CancellationToken cancel)
    {
        if (!archive.CanChange) throw new ArchiveException("This archive can be opened but not changed. Extract it and make a new one instead.");
        var result = new CompressResult();
        var items = Scan(add, intoFolder, result, cancel);
        var replaced = items.Where(i => !i.IsFolder).Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gone = remove.Select(e => e.Index).ToHashSet();
        var known = archive.Entries.Where(e => !gone.Contains(e.Index)).Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var updates = archive.Entries.Where(e => !gone.Contains(e.Index) && !(replaced.Contains(e.Path) && !e.IsFolder))
            .Select(e => new UpdateItem((uint)e.Index, null)).ToList();
        updates.AddRange(items.Where(i => !i.IsFolder || !known.Contains(i.Path)).Select(i => new UpdateItem(null, i)));

        var path = archive.FilePath;
        var staging = StagingFolder.Create(Path.GetDirectoryName(path)!);
        try
        {
            var temporary = Path.Combine(staging, Path.GetFileName(path));
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16))
                archive.WriteUpdated(output, updates, password, progress, new CallbackErrors(cancel), result);

            var expected = updates.Count - result.Problems.Count;
            using (var check = ArchiveFile.Open(temporary, password, cancel: cancel))
                if (check.Entries.Count < expected || check.Warning is not null)
                    throw new ArchiveException("The changed archive didn't pass its check, so the original was left as it was.");

            if (DownloadMark.Read(path) is { } mark) DownloadMark.Write(temporary, mark);
            cancel.ThrowIfCancellationRequested();
            archive.Dispose();
            File.Move(temporary, path, overwrite: true);
            result.Created = [path];
            result.PackedSize = new FileInfo(path).Length;
            return result;
        }
        finally { StagingFolder.Delete(staging); }
    }

    // ---- Finding files ----

    private static List<SourceItem> Scan(IReadOnlyList<string> sources, string intoFolder, CompressResult result, CancellationToken cancel)
    {
        var items = new List<SourceItem>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prefix = intoFolder.Length == 0 ? "" : intoFolder + "/";
        foreach (var source in sources.Select(s => Path.TrimEndingDirectorySeparator(Path.GetFullPath(s))).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(source);
            if (name.Length == 0) name = "Drive " + source[..1]; // "D:\" has no name of its own
            // Two folders can both be called "photos". The second becomes "photos (2)".
            name = SafePath.Unique(name, Directory.Exists(source), n => names.Contains(n));
            names.Add(name);
            if (Directory.Exists(source)) AddFolder(new DirectoryInfo(source), prefix + name);
            else if (File.Exists(source)) AddFile(new FileInfo(source), prefix + name);
            else result.Problems.Add($"{source}: it isn't there any more");
        }
        return items;

        void AddFile(FileInfo file, string path)
        {
            // OneDrive files are reparse points too, so the test is whether it points somewhere else.
            if (file.LinkTarget is not null) { result.SkippedLinks++; return; }
            items.Add(new SourceItem(file.FullName, path, false, file.Length, file.LastWriteTimeUtc, file.Attributes));
        }

        void AddFolder(DirectoryInfo folder, string path)
        {
            cancel.ThrowIfCancellationRequested();
            if (folder.LinkTarget is not null) { result.SkippedLinks++; return; } // can loop forever
            if (folder.Name.StartsWith(".essentials-", StringComparison.Ordinal)) return;
            items.Add(new SourceItem(folder.FullName, path, true, 0, folder.LastWriteTimeUtc, folder.Attributes));
            try
            {
                foreach (var child in folder.EnumerateFileSystemInfos())
                {
                    if (child is DirectoryInfo inner) AddFolder(inner, $"{path}/{child.Name}");
                    else AddFile((FileInfo)child, $"{path}/{child.Name}");
                }
            }
            catch (Exception error) when (error is UnauthorizedAccessException or IOException) { result.Problems.Add($"{folder.FullName}: {error.Message}"); }
        }
    }
}

/// <summary>Either an entry that stays as it is, or a file to add.</summary>
internal sealed record UpdateItem(uint? Existing, SourceItem? New);

[GeneratedComClass]
internal sealed unsafe partial class UpdateCallback(IReadOnlyList<UpdateItem> items, string? password, JobProgress progress, CallbackErrors errors, CompressResult result)
    : IArchiveUpdateCallback, ICryptoGetTextPassword2, ICryptoGetTextPassword
{
    // Zip compresses several files at the same time, so more than one can be open.
    private readonly List<SourceFileStream> _open = [];

    public int SetTotal(ulong total)
    {
        progress.Total = (long)total;
        return Hr.Ok;
    }

    public int SetCompleted(ulong* completed)
    {
        if (completed != null) progress.Done = (long)*completed;
        return errors.Cancel.IsCancellationRequested ? Hr.Abort : Hr.Ok;
    }

    public int GetUpdateItemInfo(uint index, int* newData, int* newProperties, uint* indexInArchive)
    {
        var item = items[(int)index];
        if (newData != null) *newData = item.New is null ? 0 : 1;
        if (newProperties != null) *newProperties = item.New is null ? 0 : 1;
        if (indexInArchive != null) *indexInArchive = item.Existing ?? uint.MaxValue;
        return Hr.Ok;
    }

    public int GetProperty(uint index, uint id, Variant* value)
    {
        *value = default;
        return errors.Run(() =>
        {
            if (items[(int)index].New is not { } item) return Hr.Ok;
            *value = (Pid)id switch
            {
                Pid.Path => Variant.From(item.Path.Replace('/', Path.DirectorySeparatorChar)),
                Pid.IsDir => Variant.From(item.IsFolder),
                Pid.Size => Variant.From(item.Size),
                Pid.Attrib => Variant.From((uint)item.Attributes & 0x37),
                Pid.MTime => Variant.From(item.Modified),
                Pid.IsAnti => Variant.From(false),
                _ => default,
            };
            return Hr.Ok;
        });
    }

    public int GetStream(uint index, nint* stream)
    {
        *stream = 0;
        return errors.Run(() =>
        {
            if (items[(int)index].New is not { IsFolder: false } item) return Hr.Ok;
            progress.File = item.Path;
            SourceFileStream file;
            try { file = new SourceFileStream(item.FullPath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                result.Problems.Add($"{item.FullPath}: {error.Message}");
                result.Files--;
                return Hr.False; // 7-Zip leaves the file out and carries on
            }
            lock (_open) _open.Add(file);
            *stream = SevenZipLibrary.Pointer<ISequentialInStream>(new ReadAdapter(file, errors));
            return Hr.Ok;
        });
    }

    public int SetOperationResult(int operationResult) => Hr.Ok;

    public int CryptoGetTextPassword2(int* isDefined, nint* value)
    {
        *isDefined = password is null ? 0 : 1;
        *value = Marshal.StringToBSTR(password ?? "");
        return Hr.Ok;
    }

    public int CryptoGetTextPassword(nint* value)
    {
        *value = 0;
        if (password is null) return Hr.Abort;
        *value = Marshal.StringToBSTR(password);
        return Hr.Ok;
    }

    public void CloseAll()
    {
        lock (_open) _open.ForEach(f => f.Dispose());
    }
}
