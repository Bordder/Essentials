namespace Essentials.FileIndex;

/// <summary>
/// "Something happened at this path." It is only a hint: the updater always looks at the disk to see what is
/// true now, so hints may arrive late, twice or in the wrong order.
/// </summary>
/// <param name="Structural">It was created, deleted or renamed, so a folder may hold different things now.</param>
/// <param name="ListFolder">The path is a folder in which something unknown changed.</param>
public readonly record struct Change(string Path, bool Structural, bool ListFolder = false);

public static class IndexUpdater
{
    /// <summary>Makes the index match the disk at each path. Returns how many paths were looked at.</summary>
    public static int Apply(VolumeIndex index, IEnumerable<Change> changes, Exclusions exclusions, CancellationToken stop)
    {
        var merged = new Dictionary<string, Change>(StringComparer.Ordinal);
        foreach (var change in changes)
            merged[change.Path] = merged.TryGetValue(change.Path, out var other)
                ? new Change(change.Path, change.Structural || other.Structural, change.ListFolder || other.ListFolder)
                : change;

        // Parents sort before what is in them, so one scan of a new folder covers every hint below it.
        var scanned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in merged.Values.OrderBy(c => c.Path, StringComparer.Ordinal))
        {
            stop.ThrowIfCancellationRequested();
            if (!change.Path.StartsWith(index.Root, StringComparison.OrdinalIgnoreCase)) continue;
            if (exclusions.Contains(change.Path)) { index.Remove(index.Find(change.Path)); continue; }
            if (change.ListFolder) ListAgain(index, change.Path, exclusions, scanned, stop);
            else Look(index, change.Path, change.Structural, exclusions, scanned, stop);
        }
        index.Sweep();
        return merged.Count;
    }

    private static void Look(VolumeIndex index, string path, bool structural, Exclusions exclusions, HashSet<string> scanned, CancellationToken stop)
    {
        if (IsCovered(path, scanned)) return;
        var folder = Path.GetDirectoryName(path);
        if (folder is null) return;

        var parent = index.Find(folder);
        if (parent < 0)
        {
            // The folder is news too. Start from there, which includes this path.
            if (folder.Length >= index.Root.Length) Look(index, folder, true, exclusions, scanned, stop);
            return;
        }
        if (!index.FlagsOf(parent).HasFlag(EntryFlags.Folder)) { Look(index, folder, true, exclusions, scanned, stop); return; }

        var existing = index.Find(path);
        if (Disk.Look(path) is { } now) Store(index, parent, existing, folder, now, structural, exclusions, scanned, stop);
        else index.Remove(existing);
    }

    private static void Store(VolumeIndex index, int parent, int existing, string folder, DiskEntry now, bool structural,
        Exclusions exclusions, HashSet<string> scanned, CancellationToken stop)
    {
        if (existing > 0)
        {
            var wasFolder = index.FlagsOf(existing).HasFlag(EntryFlags.Folder);
            var keep = wasFolder == now.IsFolder && !(structural && now.IsFolder) && index.NameOf(existing) == now.Name;
            if (keep)
            {
                index.Update(existing, now.Size, now.Modified, now.Flags);
                return;
            }
            index.Remove(existing);
        }
        var entry = index.Add(parent, now.Name, now.Size, now.Modified, now.Flags);
        if (entry < 0 || !now.IsFolder) return;
        var path = Path.Join(folder, now.Name);
        scanned.Add(path);
        // One thread: these are usually tiny, and the person may be in a game.
        if (now.ShouldEnter(path)) FolderScan.Run(index, entry, exclusions, null, stop, threads: 1);
    }

    private static void ListAgain(VolumeIndex index, string folder, Exclusions exclusions, HashSet<string> scanned, CancellationToken stop)
    {
        var entry = index.Find(folder);
        if (entry < 0) { Look(index, folder, true, exclusions, scanned, stop); return; }
        if (IsCovered(folder, scanned)) return;

        var before = index.ChildrenOf(entry);
        var now = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in FolderScan.List(folder))
        {
            var path = Path.Join(folder, child.Name);
            if (exclusions.Contains(path)) continue;
            now.Add(child.Name);
            Store(index, entry, index.Find(path), folder, child, false, exclusions, scanned, stop);
        }
        foreach (var (name, old) in before)
            if (!now.Contains(name)) index.Remove(old);
    }

    private static bool IsCovered(string path, HashSet<string> scanned)
    {
        if (scanned.Count == 0) return false;
        for (var at = path; at is not null; at = Path.GetDirectoryName(at))
            if (scanned.Contains(at)) return true;
        return false;
    }
}
