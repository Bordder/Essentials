using System.IO.Enumeration;
using System.Threading.Channels;

namespace Essentials.FileIndex;

/// <summary>What the disk says about one file or folder.</summary>
internal readonly record struct DiskEntry(string Name, long Size, uint Modified, FileAttributes Attributes)
{
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;

    public bool IsFolder => Attributes.HasFlag(FileAttributes.Directory);

    public EntryFlags Flags =>
        (IsFolder ? EntryFlags.Folder : 0) |
        (Attributes.HasFlag(FileAttributes.Hidden) ? EntryFlags.Hidden : 0) |
        (Attributes.HasFlag(FileAttributes.System) ? EntryFlags.System : 0);

    /// <summary>
    /// Junctions and links are listed but not entered, or files would show twice and loops would never end.
    /// OneDrive folders are reparse points too, but not links, so those are entered. Folders whose contents
    /// are only online are not, because listing them would download the list.
    /// </summary>
    public bool ShouldEnter(string path)
    {
        if (!IsFolder || (Attributes & RecallOnOpen) != 0) return false;
        if (!Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
        try { return new DirectoryInfo(path).LinkTarget is null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Lists folders the ordinary way. It works on every kind of drive and needs no special rights.</summary>
public static class FolderScan
{
    private static readonly EnumerationOptions Everything = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
        BufferSize = 64 * 1024,
    };

    /// <summary>Adds everything below a folder that is already in the index. Blocks until it is done.</summary>
    public static void Run(VolumeIndex index, int folder, Exclusions exclusions, Action<int>? progress, CancellationToken stop, int threads = 0)
    {
        stop.ThrowIfCancellationRequested();
        if (threads <= 0) threads = Math.Clamp(Environment.ProcessorCount, 2, 8);
        var queue = Channel.CreateUnbounded<(int Entry, string Path)>();
        var open = 1;
        var added = 0;
        queue.Writer.TryWrite((folder, index.PathOf(folder)));

        if (threads == 1) Work();
        else
        {
            var workers = new Task[threads];
            for (var i = 0; i < threads; i++)
                workers[i] = Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try { Task.WaitAll(workers); }
            catch (AggregateException error) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error.InnerExceptions[0]); }
        }

        void Work()
        {
            if (threads > 1) Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            var children = new List<DiskEntry>();
            try
            {
                while (queue.Reader.WaitToReadAsync(stop).AsTask().GetAwaiter().GetResult())
                {
                    while (queue.Reader.TryRead(out var next))
                    {
                        stop.ThrowIfCancellationRequested();
                        children.Clear();
                        children.AddRange(List(next.Path));
                        foreach (var child in children)
                        {
                            var path = child.IsFolder || exclusions.Folders.Count > 0 ? Path.Join(next.Path, child.Name) : "";
                            if (exclusions.Contains(path)) continue;
                            var entry = index.Add(next.Entry, child.Name, child.Size, child.Modified, child.Flags);
                            if (entry > 0 && child.ShouldEnter(path))
                            {
                                Interlocked.Increment(ref open);
                                queue.Writer.TryWrite((entry, path));
                            }
                        }
                        progress?.Invoke(Interlocked.Add(ref added, children.Count));
                        if (Interlocked.Decrement(ref open) == 0) queue.Writer.TryComplete();
                    }
                }
            }
            catch (Exception error)
            {
                queue.Writer.TryComplete(error); // stops the other workers too
                throw;
            }
        }
    }

    /// <summary>What is directly in a folder. A folder that can't be read counts as empty.</summary>
    internal static IEnumerable<DiskEntry> List(string folder)
    {
        FileSystemEnumerable<DiskEntry> entries;
        try
        {
            entries = new FileSystemEnumerable<DiskEntry>(folder, (ref FileSystemEntry e) =>
                new DiskEntry(e.FileName.ToString(), e.IsDirectory ? 0 : e.Length, FileTimes.ToSeconds(e.LastWriteTimeUtc.UtcDateTime), e.Attributes), Everything);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { yield break; }

        using var enumerator = entries.GetEnumerator();
        while (true)
        {
            // A folder can vanish, or a drive can be pulled out, while it is being read.
            try { if (!enumerator.MoveNext()) yield break; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { yield break; }
            yield return enumerator.Current;
        }
    }
}
