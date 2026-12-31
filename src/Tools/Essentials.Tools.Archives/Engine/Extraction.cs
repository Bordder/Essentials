using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Essentials.Tools.Archives.Engine;

public sealed class ExtractResult
{
    public int Files { get; internal set; }
    public long Bytes { get; internal set; }

    /// <summary>Files that could not be extracted, each with the reason.</summary>
    public List<string> Problems { get; } = [];

    /// <summary>Symbolic links left out on purpose, because they can point anywhere on the PC.</summary>
    public int SkippedLinks { get; internal set; }

    /// <summary>What now exists in the destination. Filled in by <see cref="ExtractJob"/>.</summary>
    public IReadOnlyList<string> Created { get; internal set; } = [];
}

/// <summary>Decides where each entry goes and writes it.</summary>
internal sealed class FileSink
{
    private readonly string _root;
    private readonly string _prefix;
    private readonly Dictionary<string, string> _taken = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _written = new(StringComparer.Ordinal);
    private readonly byte[]? _zone;

    public FileSink(string root, string dropPrefix, IReadOnlyList<ArchiveEntry> all, byte[]? zone = null)
    {
        _root = Path.GetFullPath(root);
        _prefix = dropPrefix.Length == 0 ? "" : dropPrefix + "/";
        _zone = zone;
        // A folder keeps its name when a file in the archive clashes with it.
        foreach (var entry in all.Where(e => e.IsFolder)) _taken.TryAdd(Relative(entry), "/" + entry.Path);
    }

    private string Relative(ArchiveEntry entry)
        => _prefix.Length > 0 && entry.Path.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase) ? entry.Path[_prefix.Length..] : entry.Path;

    public void CreateFolder(ArchiveEntry entry)
    {
        var relative = Relative(entry);
        if (relative.Length > 0) Directory.CreateDirectory(Path.Combine(_root, relative));
    }

    public FileStream Create(ArchiveEntry entry)
    {
        var path = Claim(entry);
        return new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16);
    }

    /// <summary>Two names that differ only in capitals are two files on Linux but one on Windows, so the second gets a number.</summary>
    private string Claim(ArchiveEntry entry)
    {
        var relative = SafePath.Unique(Relative(entry), isFolder: false,
            p => _taken.TryGetValue(p, out var owner) && owner != entry.Path);
        _taken[relative] = entry.Path;
        var full = Path.GetFullPath(Path.Combine(_root, relative));
        // SafePath already guarantees this. It is checked again because the cost of being wrong is high.
        if (!full.StartsWith(Path.TrimEndingDirectorySeparator(_root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The name points outside the destination.");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        _written[entry.Path] = full;
        return full;
    }

    public void Finish(FileStream stream, ArchiveEntry entry)
    {
        var path = stream.Name;
        stream.Dispose();
        if (_zone is not null) DownloadMark.Write(path, _zone);
        if (entry.Modified is { } time)
        {
            try { File.SetLastWriteTimeUtc(path, time); }
            catch (ArgumentOutOfRangeException) { } // a date Windows can't store
        }
        if (entry.Attributes != 0) File.SetAttributes(path, entry.Attributes);
    }

    public void Discard(FileStream stream, ArchiveEntry entry)
    {
        stream.Dispose();
        File.Delete(stream.Name);
        _written.Remove(entry.Path);
    }

    /// <summary>Hard links hold no data. They become normal copies of the file they repeat.</summary>
    public void FinishCopies(IEnumerable<ArchiveEntry> chosen, ExtractResult result, CancellationToken cancel)
    {
        foreach (var entry in chosen.Where(e => e.CopyOf is not null && !_written.ContainsKey(e.Path)))
        {
            cancel.ThrowIfCancellationRequested();
            if (!_written.TryGetValue(SafePath.Clean(entry.CopyOf!), out var source))
            {
                result.Problems.Add($"{entry.Path}: it repeats a file that wasn't extracted");
                continue;
            }
            File.Copy(source, Claim(entry), overwrite: true);
            result.Files++;
        }
    }
}

[GeneratedComClass]
internal sealed unsafe partial class ExtractCallback(IReadOnlyList<ArchiveEntry> chosen, FileSink? sink, string? password, JobProgress progress, CallbackErrors errors)
    : IArchiveExtractCallback, ICryptoGetTextPassword
{
    private const int ModeExtract = 0;
    private readonly Dictionary<uint, ArchiveEntry> _entries = chosen.ToDictionary(e => (uint)e.Index);
    private ArchiveEntry? _entry;
    private FileStream? _file;
    private bool _failedToCreate;
    private bool _passwordWorked;

    /// <summary>When set, everything goes here and no files are made.</summary>
    public Stream? Direct { get; init; }

    public ExtractResult Result { get; } = new();
    public bool WrongPassword { get; private set; }

    /// <summary>Links are skipped or copied afterwards. Folders come from the paths.</summary>
    public bool HasData(ArchiveEntry entry)
    {
        if (sink is null) return !entry.IsFolder;
        if (entry.IsFolder) sink.CreateFolder(entry);
        else if (entry.LinkTo is not null) Result.SkippedLinks++;
        else return entry.CopyOf is null || entry.Size > 0;
        return false;
    }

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

    public int GetStream(uint index, nint* stream, int askMode)
    {
        *stream = 0;
        CloseCurrent();
        _failedToCreate = false;
        if (!_entries.TryGetValue(index, out _entry)) return Hr.Ok;
        progress.File = _entry.Path;
        if (askMode != ModeExtract) return Hr.Ok;
        return errors.Run(() =>
        {
            Stream target;
            if (Direct is not null) target = Direct;
            else
            {
                try { target = _file = sink!.Create(_entry); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException && !IsDiskFull(error))
                {
                    _failedToCreate = true;
                    Result.Problems.Add($"{_entry.Path}: {error.Message}");
                    return Hr.Ok;
                }
            }
            *stream = SevenZipLibrary.Pointer<ISequentialOutStream>(new ForwardWriteAdapter(target, errors));
            return Hr.Ok;
        });
    }

    public int PrepareOperation(int askMode) => Hr.Ok;

    public int SetOperationResult(int result) => errors.Run(() =>
    {
        if (_entry is not { } entry || _failedToCreate) return Hr.Ok;
        _entry = null;
        var file = _file;
        _file = null;
        if (result == 0)
        {
            _passwordWorked |= entry.IsEncrypted;
            Result.Files++;
            Result.Bytes += file?.Length ?? entry.Size ?? 0;
            if (file is not null) sink!.Finish(file, entry);
            return Hr.Ok;
        }

        if (file is not null) sink!.Discard(file, entry);
        // 2 and 3 are bad data and bad checksum, which is how older encryption shows a wrong password.
        if (result == 9 || (entry.IsEncrypted && !_passwordWorked && result is 2 or 3))
        {
            if (entry.IsEncrypted || result == 9)
            {
                WrongPassword = true;
                return Hr.Abort;
            }
        }
        Result.Problems.Add($"{entry.Path}: {Describe(result)}");
        return Hr.Ok;
    });

    public int CryptoGetTextPassword(nint* value)
    {
        *value = 0;
        if (password is null) return Hr.Abort;
        *value = Marshal.StringToBSTR(password);
        return Hr.Ok;
    }

    public void CloseCurrent()
    {
        if (_file is { } file && _entry is { } entry) sink!.Discard(file, entry);
        _file = null;
    }

    private static string Describe(int result) => result switch
    {
        1 => "it uses a compression method this tool doesn't know",
        4 => "its data is in a part that is missing",
        5 => "the archive ends too early",
        _ => "its data is damaged",
    };

    internal static bool IsDiskFull(Exception error) => (error.HResult & 0xFFFF) is 0x70 or 0x27;
}
