namespace Essentials.Tools.Archives.Engine;

public enum Clash { KeepBoth, Replace, Skip }

public sealed record ExtractOptions
{
    /// <summary>Puts several loose files in a folder named after the archive, so they don't scatter.</summary>
    public bool TidyFolder { get; init; } = true;

    public Clash WhenExists { get; init; } = Clash.KeepBoth;
}

/// <summary>
/// Extracts into a hidden folder beside the destination, then moves the result into place. A cancelled or
/// failed job therefore leaves nothing behind and never damages files that were already there.
/// </summary>
public static class ExtractJob
{
    public static ExtractResult Run(ArchiveFile archive, string destination, ExtractOptions options, string? password,
        JobProgress progress, CancellationToken cancel, IReadOnlyCollection<ArchiveEntry>? only = null, string dropPrefix = "")
    {
        destination = Path.GetFullPath(destination);
        CheckSpace(archive, only, destination);
        var createdDestination = !Directory.Exists(destination);
        Directory.CreateDirectory(destination);
        var staging = StagingFolder.Create(destination);
        try
        {
            var result = archive.ExtractTo(staging, only, dropPrefix, password, progress, cancel);
            cancel.ThrowIfCancellationRequested();
            progress.File = "Moving into place";
            result.Created = Place(archive, staging, destination, options, only is null);
            return result;
        }
        finally
        {
            StagingFolder.Delete(staging);
            if (createdDestination && !Directory.EnumerateFileSystemEntries(destination).Any()) Directory.Delete(destination);
        }
    }

    private static List<string> Place(ArchiveFile archive, string staging, string destination, ExtractOptions options, bool everything)
    {
        var top = Directory.GetFileSystemEntries(staging);
        if (top.Length == 0) return [];
        if (everything && options.TidyFolder && top.Length > 1)
        {
            var folder = Path.Combine(destination, FolderNameFor(archive.FilePath));
            if (options.WhenExists == Clash.KeepBoth || File.Exists(folder)) folder = SafePath.Unique(folder, isFolder: true, SafePath.Exists);
            Directory.CreateDirectory(folder);
            foreach (var item in top) Merge(item, Path.Combine(folder, Path.GetFileName(item)), options.WhenExists);
            return [folder];
        }

        var created = new List<string>();
        foreach (var item in top)
        {
            var target = Path.Combine(destination, Path.GetFileName(item));
            if (options.WhenExists == Clash.KeepBoth) target = SafePath.Unique(target, Directory.Exists(item), SafePath.Exists);
            Merge(item, target, options.WhenExists);
            created.Add(target);
        }
        return created;
    }

    private static void Merge(string source, string target, Clash clash)
    {
        if (Directory.Exists(source))
        {
            if (File.Exists(target)) target = SafePath.Unique(target, isFolder: true, SafePath.Exists);
            if (!Directory.Exists(target))
            {
                Directory.Move(source, target);
                return;
            }
            foreach (var child in Directory.GetFileSystemEntries(source)) Merge(child, Path.Combine(target, Path.GetFileName(child)), clash);
            return;
        }

        // A file never replaces a whole folder.
        if (Directory.Exists(target)) target = SafePath.Unique(target, isFolder: false, SafePath.Exists);
        if (File.Exists(target))
        {
            if (clash == Clash.Skip) return;
            if (clash == Clash.KeepBoth) target = SafePath.Unique(target, isFolder: false, SafePath.Exists);
            else if ((File.GetAttributes(target) & FileAttributes.ReadOnly) != 0) File.SetAttributes(target, FileAttributes.Normal);
        }
        File.Move(source, target, overwrite: clash == Clash.Replace);
    }

    /// <summary>"photos.tar.gz" and "photos.part1.rar" both become "photos".</summary>
    public static string FolderNameFor(string archivePath)
    {
        var name = Path.GetFileName(archivePath);
        if (name.Length > 4 && name[^4] == '.' && name[^3..].All(char.IsAsciiDigit)) name = name[..^4];
        name = name[..^SafePath.ExtensionOf(name).Length];
        if (Path.GetExtension(name) is { Length: > 5 } part && part.StartsWith(".part", StringComparison.OrdinalIgnoreCase) && part[5..].All(char.IsAsciiDigit))
            name = name[..^part.Length];
        name = SafePath.CleanName(name);
        return name.Length == 0 ? "Extracted" : name;
    }

    private static void CheckSpace(ArchiveFile archive, IReadOnlyCollection<ArchiveEntry>? only, string destination)
    {
        long free;
        try { free = new DriveInfo(Path.GetPathRoot(destination)!).AvailableFreeSpace; }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException) { return; } // network folders have no drive letter
        var needed = (only ?? archive.Entries).Sum(e => e.Size ?? 0);
        if (needed > free)
            throw new ArchiveException($"This needs {Sizes.Format(needed)}, but only {Sizes.Format(free)} is free on {Path.GetPathRoot(destination)}.");
    }
}

/// <summary>A hidden work folder on the same drive as the destination, so the final move is instant.</summary>
internal static class StagingFolder
{
    public static string Create(string beside)
    {
        var path = Path.Combine(beside, $".essentials-{Guid.NewGuid():N}"[..20]);
        Directory.CreateDirectory(path).Attributes |= FileAttributes.Hidden;
        return path;
    }

    public static void Delete(string path)
    {
        // An antivirus scan often holds a new file for a moment.
        for (var attempt = 1; Directory.Exists(path); attempt++)
        {
            try
            {
                foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories))
                    if (file.IsReadOnly) file.IsReadOnly = false;
                Directory.Delete(path, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (attempt == 5) return;
                Thread.Sleep(100 * attempt);
            }
        }
    }
}

public static class Sizes
{
    public static string Format(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{bytes} {(bytes == 1 ? "byte" : "bytes")}" : $"{value:0.#} {units[unit]}";
    }
}
