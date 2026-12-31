using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text.RegularExpressions;

namespace Essentials.Tools.Archives.Engine;

/// <param name="Path">Cleaned path with forward slashes.</param>
/// <param name="LinkTo">Set when the entry is a symbolic link, which is never created.</param>
/// <param name="CopyOf">Set when the entry has no data of its own and repeats another file in the archive.</param>
public sealed record ArchiveEntry(
    int Index, string Path, bool IsFolder, long? Size, long? PackedSize, DateTime? Modified,
    bool IsEncrypted, FileAttributes Attributes, string? LinkTo = null, string? CopyOf = null)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    public bool IsInside(string folder) => folder.Length == 0 || Path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);
}

/// <summary>An open archive. Not thread safe: run one operation at a time, off the UI thread.</summary>
public sealed partial class ArchiveFile : IDisposable
{
    private readonly Format _format;
    private readonly IInArchive _native;
    private readonly Stream _stream;
    private bool _closed;

    /// <summary>The file the person opened, or the first part of a set.</summary>
    public string FilePath { get; }

    /// <summary>What to call it, for example "Tar + gzip".</summary>
    public string FormatName { get; }

    public IReadOnlyList<ArchiveEntry> Entries { get; }

    /// <summary>The password that opened the file list, if it needed one.</summary>
    public string? Password { get; }

    /// <summary>Damage found while opening. The readable part is still listed.</summary>
    public string? Warning { get; }

    /// <summary>True when files can be added and removed.</summary>
    public bool CanChange { get; }

    /// <summary>Size on disk of the archive, all parts together.</summary>
    public long PackedSize { get; }

    public long TotalSize => Entries.Sum(e => e.Size ?? 0);
    public bool IsEncrypted => Password is not null || Entries.Any(e => e.IsEncrypted);

    private ArchiveFile(string path, Format format, IInArchive native, Stream stream, string? password, string? outerFormat, long packedSize)
    {
        FilePath = path;
        Password = password;
        PackedSize = packedSize;
        FormatName = outerFormat is null ? DisplayName(format.Name) : $"{DisplayName(format.Name)} + {outerFormat.ToLowerInvariant()}";
        _format = format;
        _native = native;
        _stream = stream;
        Warning = DescribeDamage(ArchiveNumber(Pid.ErrorFlags) ?? 0);
        Entries = ReadEntries(outerFormat is null ? null : TarName(SplitPart().Replace(Path.GetFileName(path), "")));
        CanChange = Warning is null && outerFormat is null && stream is FileStream && format.Name is "7z" or "zip" or "tar"
            && Entries.All(e => e.Path.Length > 0) && !IsProgram(path);
    }

    // ---- Opening ----

    /// <exception cref="ArchivePasswordException">The file list itself is encrypted.</exception>
    public static ArchiveFile Open(string path, string? password = null, JobProgress? progress = null, CancellationToken cancel = default)
    {
        path = FirstVolume(Path.GetFullPath(path));
        if (Directory.Exists(path)) throw new ArchiveException("That is a folder, not an archive.");
        if (!File.Exists(path)) throw new ArchiveException($"{Path.GetFileName(path)} isn't there any more.");
        if (new FileInfo(path).Length == 0) throw new ArchiveException($"{Path.GetFileName(path)} is empty. The download may not have finished.");

        var stream = OpenParts(path);
        var size = stream.Length;
        ArchiveFile? outer = null;
        try
        {
            outer = Open(path, stream, password, null, size, cancel);
            return outer.UnwrapTar(password, progress ?? new JobProgress(), cancel) ?? outer;
        }
        catch
        {
            outer?.Dispose();
            stream.Dispose();
            throw;
        }
    }

    private static unsafe ArchiveFile Open(string path, Stream stream, string? password, string? outerFormat, long size, CancellationToken cancel)
    {
        var askedForPassword = false;
        foreach (var format in outerFormat is null ? Candidates(path, stream) : [SevenZipLibrary.Instance["tar"]])
        {
            stream.Position = 0;
            var errors = new CallbackErrors(cancel);
            var callback = new OpenCallback(path, password, errors);
            var native = SevenZipLibrary.Instance.Create<IInArchive>(format);
            // Self-extracting programs keep the archive after the program code.
            ulong maxCheck = IsProgram(path) ? 1u << 23 : 0u;
            var result = native.Open(new ReadAdapter(stream, errors), &maxCheck, callback);
            askedForPassword |= callback.WasAsked;
            if (result == Hr.Ok) return new ArchiveFile(path, format, native, stream, callback.WasAsked ? password : null, outerFormat, size);
            native.Close();
            SevenZipLibrary.Release(native);
            callback.CloseVolumes();
            errors.ThrowIfAny();
        }
        if (askedForPassword) throw new ArchivePasswordException(wasWrong: password is not null);
        throw new ArchiveException($"{Path.GetFileName(path)} isn't an archive this tool can open, or it is badly damaged.");
    }

    /// <summary>A .tar.gz is a tar inside a gzip. People expect to see the files, so this opens both layers.</summary>
    private ArchiveFile? UnwrapTar(string? password, JobProgress progress, CancellationToken cancel)
    {
        if (_format.Name is not ("gzip" or "bzip2" or "xz" or "zstd" or "lzma" or "lzma86" or "Z") || Entries.Count != 1) return null;
        if (!Entries[0].Path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) return null;

        var temporary = new FileStream(Path.Combine(Path.GetTempPath(), $"essentials-{Guid.NewGuid():N}.tar"), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
        try
        {
            var problem = ReadSingleTo(temporary, password, progress, cancel);
            var inner = Open(FilePath, temporary, password, DisplayName(_format.Name), PackedSize, cancel);
            if (problem is not null && inner.Warning is null) inner = inner.WithWarning(problem);
            Dispose();
            return inner;
        }
        catch (ArchiveException error) when (error is not ArchivePasswordException && Warning is null)
        {
            temporary.Dispose();
            return null; // Named .tar but isn't one. Show the outer layer instead.
        }
        catch
        {
            temporary.Dispose();
            throw;
        }
    }

    private ArchiveFile WithWarning(string warning) => new(this, warning);

    private ArchiveFile(ArchiveFile other, string warning)
    {
        (FilePath, FormatName, Entries, Password, PackedSize) = (other.FilePath, other.FormatName, other.Entries, other.Password, other.PackedSize);
        (_format, _native, _stream) = (other._format, other._native, other._stream);
        Warning = warning;
    }

    private static List<Format> Candidates(string path, Stream stream)
    {
        // The disc image signature sits 32 KB into the file.
        var head = new byte[0x8800];
        stream.Position = 0;
        var length = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);

        var all = SevenZipLibrary.Instance.Formats;
        var span = head.AsSpan(0, length);
        var found = new List<Format>();
        foreach (var format in all) if (format.HasSignature(span)) found.Add(format);

        var name = SplitPart().Replace(Path.GetFileName(path), "");
        var extension = Path.GetExtension(name).TrimStart('.');
        // A file that is one thing but named another still opens, because the contents are tried first.
        found.AddRange(all.Where(f => f.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)));
        if (IsProgram(path)) found.InsertRange(0, new[] { "7z", "Rar5", "Rar", "zip", "Cab", "Nsis" }.Select(n => SevenZipLibrary.Instance[n]));
        return [.. found.Distinct()];
    }

    private static bool IsProgram(string path) => Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\.\d{3,}$")]
    private static partial Regex SplitPart();

    [GeneratedRegex(@"^(?<stem>.+\.part)(?<number>\d+)(?<end>\.rar)$", RegexOptions.IgnoreCase)]
    private static partial Regex RarPart();

    [GeneratedRegex(@"^(?<stem>.+)\.(?<kind>[rz])\d{2,}$", RegexOptions.IgnoreCase)]
    private static partial Regex OldPart();

    /// <summary>Finds part one when somebody opens part three.</summary>
    public static string FirstVolume(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileName(path);
        string? first = null;
        if (RarPart().Match(name) is { Success: true } rar)
            first = rar.Groups["stem"].Value + "1".PadLeft(rar.Groups["number"].Length, '0') + rar.Groups["end"].Value;
        else if (OldPart().Match(name) is { Success: true } old)
            first = old.Groups["stem"].Value + (old.Groups["kind"].Value is "r" or "R" ? ".rar" : ".zip");
        else if (SplitPart().Match(name) is { Success: true } split)
            first = name[..split.Index] + "." + "1".PadLeft(split.Length - 1, '0');
        if (first is null) return path;
        var candidate = Path.Combine(folder, first);
        if (File.Exists(candidate)) return candidate;
        throw new ArchiveException($"This is one part of a set, and {first} is missing. Put all the parts in the same folder.");
    }

    private static Stream OpenParts(string path)
    {
        var split = SplitPart().Match(path);
        if (!split.Success) return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var parts = new List<string>();
        for (var i = 1; ; i++)
        {
            var part = path[..split.Index] + "." + i.ToString().PadLeft(split.Length - 1, '0');
            if (!File.Exists(part)) return SplitStream.OpenRead(parts);
            parts.Add(part);
        }
    }

    private static string? TarName(string name) => Path.GetFileNameWithoutExtension(name);

    private static string DisplayName(string format) => format switch
    {
        "7z" => "7z", "zip" => "ZIP", "Rar" or "Rar5" => "RAR", "tar" => "TAR", "zstd" => "Zstandard", "Compound" => "Installer",
        "Nsis" => "Installer", "gzip" => "GZIP", "bzip2" => "BZIP2", "xz" => "XZ", "lzma" or "lzma86" => "LZMA", _ => format.ToUpperInvariant(),
    };

    private static string? DescribeDamage(long flags) => flags switch
    {
        0 => null,
        _ when (flags & 32) != 0 => "This archive ends too early. The download may not have finished, or a part is missing.",
        _ when (flags & 64) != 0 && (flags & ~64) == 0 => null, // Extra bytes at the end are harmless.
        _ => "This archive is damaged. Some files may be missing or broken.",
    };

    // ---- Reading the list ----

    private unsafe T Property<T>(uint index, Pid id, Func<Variant, T> convert)
    {
        Variant value = default;
        SevenZipLibrary.Check(_native.GetProperty(index, (uint)id, &value));
        try { return convert(value); }
        finally { value.Clear(); }
    }

    private unsafe long? ArchiveNumber(Pid id)
    {
        Variant value = default;
        if (_native.GetArchiveProperty((uint)id, &value) != Hr.Ok) return null;
        try { return value.Number; }
        finally { value.Clear(); }
    }

    private unsafe List<ArchiveEntry> ReadEntries(string? outerName)
    {
        uint count;
        SevenZipLibrary.Check(_native.GetNumberOfItems(&count));
        var entries = new List<ArchiveEntry>((int)Math.Min(count, 1 << 20));
        for (uint i = 0; i < count; i++)
        {
            if (Property(i, Pid.IsAltStream, v => v.IsTrue)) continue;
            var raw = Property(i, Pid.Path, v => v.Text);
            if (_format.Name == "Iso") raw = NameRepair.FromUtf8(raw);
            var path = SafePath.Clean(string.IsNullOrEmpty(raw) ? NameWithoutPath(count) : raw);
            if (path.Length == 0) continue; // the "./" folder that many tar files start with
            var attributes = (uint)(Property(i, Pid.Attrib, v => v.Number) ?? 0);
            entries.Add(new ArchiveEntry((int)i, path,
                Property(i, Pid.IsDir, v => v.IsTrue),
                Property(i, Pid.Size, v => v.Number),
                Property(i, Pid.PackSize, v => v.Number),
                Property(i, Pid.MTime, v => v.Time),
                Property(i, Pid.Encrypted, v => v.IsTrue),
                (FileAttributes)attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden),
                LinkTarget(i, attributes),
                Text(i, Pid.HardLink) ?? Text(i, Pid.CopyLink)));
        }
        return entries;

        string? Text(uint index, Pid id) => Property(index, id, v => v.Text) is { Length: > 0 } text ? text : null;

        // Unix links in ZIP and 7z only show in the high half of the attributes.
        string? LinkTarget(uint index, uint attributes) => Text(index, Pid.SymLink)
            ?? ((attributes & 0x8000) != 0 && (attributes >> 28) == 0xA ? "?" : (attributes & 0x400) != 0 ? "?" : null);

        // Gzip and similar hold one file and often no name, so it comes from the archive's own name.
        string NameWithoutPath(uint total)
        {
            var name = outerName ?? SplitPart().Replace(Path.GetFileName(FilePath), "");
            var extension = Path.GetExtension(name).ToLowerInvariant();
            var stem = Path.GetFileNameWithoutExtension(name);
            if (extension is ".tgz" or ".tbz" or ".tbz2" or ".txz" or ".tzst" or ".tlz" or ".taz") return stem + ".tar";
            return total == 1 && stem.Length > 0 ? stem : "unnamed";
        }
    }

    // ---- Extracting ----

    /// <summary>
    /// Writes entries under <paramref name="folder"/>, which should be empty. <paramref name="only"/> is null for everything.
    /// <paramref name="dropPrefix"/> is the folder inside the archive that the paths start from.
    /// </summary>
    public ExtractResult ExtractTo(string folder, IReadOnlyCollection<ArchiveEntry>? only, string dropPrefix, string? password,
        JobProgress progress, CancellationToken cancel)
        => Run(new FileSink(folder, dropPrefix, Entries, DownloadMark.Read(FilePath)), only, password, progress, cancel);

    /// <summary>Reads everything and checks the checksums without writing anything.</summary>
    public ExtractResult Test(string? password, JobProgress progress, CancellationToken cancel)
        => Run(null, null, password, progress, cancel);

    private unsafe ExtractResult Run(FileSink? sink, IReadOnlyCollection<ArchiveEntry>? only, string? password, JobProgress progress, CancellationToken cancel)
    {
        password ??= Password;
        var chosen = (only ?? Entries).ToList();
        if (password is null && chosen.Any(e => e.IsEncrypted)) throw new ArchivePasswordException(wasWrong: false);

        var errors = new CallbackErrors(cancel);
        var callback = new ExtractCallback(chosen, sink, password, progress, errors);
        var indices = chosen.Where(callback.HasData).Select(e => (uint)e.Index).Order().ToArray();
        try
        {
            if (indices.Length > 0)
            {
                int result;
                fixed (uint* pointer = indices) result = _native.Extract(pointer, (uint)indices.Length, sink is null ? 1 : 0, callback);
                callback.CloseCurrent();
                if (callback.WrongPassword) throw new ArchivePasswordException(wasWrong: true);
                errors.ThrowIfAny();
                if (result != Hr.Ok && callback.Result.Problems.Count == 0) SevenZipLibrary.Check(result);
            }
        }
        finally { callback.CloseCurrent(); }
        sink?.FinishCopies(chosen, callback.Result, cancel);
        return callback.Result;
    }

    private unsafe string? ReadSingleTo(Stream target, string? password, JobProgress progress, CancellationToken cancel)
    {
        var errors = new CallbackErrors(cancel);
        var callback = new ExtractCallback([.. Entries], null, password, progress, errors) { Direct = target };
        uint index = 0;
        var result = _native.Extract(&index, 1, 0, callback);
        errors.ThrowIfAny();
        if (callback.Result.Problems.Count > 0) return DescribeDamage(32);
        SevenZipLibrary.Check(result);
        return Warning;
    }

    /// <summary>Writes this archive again with entries added, kept or left out.</summary>
    internal void WriteUpdated(Stream output, List<UpdateItem> items, string? password, JobProgress progress, CallbackErrors errors, CompressResult result)
    {
        password ??= Password;
        ArchiveWriter.CheckPassword(password, _format.Name == "zip");
        var writer = (IOutArchive)_native;
        if (_format.Name is "zip" or "7z") ArchiveWriter.Configure(_native, _format.Name == "zip", Strength.Normal, password, hideNames: Password is not null);
        var callback = new UpdateCallback(items, password, progress, errors, result);
        var code = writer.UpdateItems(new WriteAdapter(output, errors), (uint)items.Count, callback);
        callback.CloseAll();
        errors.ThrowIfAny();
        SevenZipLibrary.Check(code);
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _native.Close();
        SevenZipLibrary.Release(_native);
        _stream.Dispose();
    }

    [GeneratedComClass]
    private sealed unsafe partial class OpenCallback(string path, string? password, CallbackErrors errors)
        : IArchiveOpenCallback, IArchiveOpenVolumeCallback, ICryptoGetTextPassword
    {
        private readonly List<FileStream> _volumes = [];

        public bool WasAsked { get; private set; }

        public int SetTotal(ulong* files, ulong* bytes) => Hr.Ok;
        public int SetCompleted(ulong* files, ulong* bytes) => errors.Cancel.IsCancellationRequested ? Hr.Abort : Hr.Ok;

        public int GetProperty(uint id, Variant* value)
        {
            *value = default;
            if ((Pid)id == (Pid)4) *value = Variant.From(Path.GetFileName(path)); // kpidName
            return Hr.Ok;
        }

        public int GetStream(char* name, nint* stream)
        {
            *stream = 0;
            return errors.Run(() =>
            {
                // The name comes from the archive, so only its last part counts and it stays in this folder.
                var file = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileName(new string(name)));
                if (!File.Exists(file)) return Hr.False;
                var volume = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                _volumes.Add(volume);
                *stream = SevenZipLibrary.Pointer<IInStream>(new ReadAdapter(volume, errors));
                return Hr.Ok;
            });
        }

        public int CryptoGetTextPassword(nint* value)
        {
            WasAsked = true;
            *value = 0;
            if (password is null) return Hr.Abort;
            *value = Marshal.StringToBSTR(password);
            return Hr.Ok;
        }

        public void CloseVolumes() => _volumes.ForEach(v => v.Dispose());
    }
}
