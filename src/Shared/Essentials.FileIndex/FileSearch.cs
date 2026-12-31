namespace Essentials.FileIndex;

public enum SortBy { BestMatch, Name, Folder, Size, Modified }

public sealed record SearchOptions
{
    public FileType Type { get; init; } = FileTypes.Everything;
    public SortBy Sort { get; init; }
    public bool Descending { get; init; }
    public bool IncludeHidden { get; init; } = true;
    /// <summary>How many of the matches to return. All of them are counted.</summary>
    public int Limit { get; init; } = 2000;
}

public sealed record FoundItem(string Name, string Folder, string Path, bool IsFolder, bool IsHidden, long Size, DateTime? Modified);

public sealed record SearchResult(IReadOnlyList<FoundItem> Items, int Total);

/// <summary>Runs a query over every drive, using all processor cores.</summary>
public static class FileSearch
{
    private const int Step = 32 * 1024;

    private readonly record struct Hit(long Key, int Entry);

    public static SearchResult Run(IReadOnlyList<VolumeIndex> drives, Query query, SearchOptions options, CancellationToken stop)
    {
        var total = 0;
        var found = new List<(long Key, FoundItem Item)>();
        foreach (var index in drives)
        {
            // The lock belongs to this thread. The workers only read while it is held.
            index.Lock.EnterReadLock();
            try
            {
                var (hits, count) = SearchDrive(index, query, options, stop);
                total += count;
                foreach (var hit in hits) found.Add((hit.Key, Describe(index, hit.Entry)));
            }
            finally { index.Lock.ExitReadLock(); }
        }

        var direction = options.Descending ? -1 : 1;
        found.Sort((a, b) =>
        {
            var order = direction * a.Key.CompareTo(b.Key);
            if (order == 0 && options.Sort == SortBy.Folder) order = direction * CompareNames(a.Item.Folder, b.Item.Folder);
            if (order == 0) order = (options.Sort == SortBy.Name ? direction : 1) * CompareNames(a.Item.Name, b.Item.Name);
            return order != 0 ? order : string.CompareOrdinal(a.Item.Path, b.Item.Path);
        });
        return new SearchResult([.. found.Take(options.Limit).Select(f => f.Item)], total);
    }

    private static (List<Hit> Hits, int Total) SearchDrive(VolumeIndex index, Query query, SearchOptions options, CancellationToken stop)
    {
        var comparer = new HitComparer(index, options);
        var best = new List<Hit>();
        var total = 0;
        var parallel = new ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = Environment.ProcessorCount };
        Parallel.For(0, (index.Used + Step - 1) / Step, parallel,
            () => new Worker(comparer, options.Limit),
            (step, _, worker) =>
            {
                var end = Math.Min(index.Used, (step + 1) * Step);
                for (var entry = Math.Max(1, step * Step); entry < end; entry++)
                {
                    var flags = index.Flags(entry);
                    if ((flags & EntryFlags.Deleted) != 0) continue;
                    if (!options.IncludeHidden && (flags & (EntryFlags.Hidden | EntryFlags.System)) != 0) continue;
                    if (options.Type != FileTypes.Everything && !options.Type.Matches(index.Name(entry), (flags & EntryFlags.Folder) != 0)) continue;
                    var match = query.Check(index, entry, worker.Buffer);
                    if (match != Query.Match.No) worker.Add(new Hit(Key(index, entry, query, match, options.Sort), entry));
                }
                return worker;
            },
            worker =>
            {
                lock (best)
                {
                    best.AddRange(worker.Hits);
                    total += worker.Total;
                }
            });
        best.Sort(comparer);
        if (best.Count > options.Limit) best.RemoveRange(options.Limit, best.Count - options.Limit);
        return (best, total);
    }

    /// <summary>The number to sort by. Lower comes first unless the order is turned around.</summary>
    private static long Key(VolumeIndex index, int entry, Query query, Query.Match match, SortBy sort) => sort switch
    {
        SortBy.Size => index.Size(entry),
        SortBy.Modified => index.Modified(entry),
        SortBy.BestMatch => Rank(index, entry, query, match),
        _ => 0,
    };

    /// <summary>
    /// Exact names first, then names that start with the word, then the start of a later word, then anywhere.
    /// Caches and system folders are pushed down two steps. Ties go to the shorter name, then the newer file.
    /// </summary>
    private static long Rank(VolumeIndex index, int entry, Query query, Query.Match match)
    {
        var name = index.Name(entry);
        long tier = 3;
        if (match == Query.Match.ThroughPath) tier = 5;
        else if (query.MainWord is { } word)
        {
            var at = name.IndexOf(word, StringComparison.OrdinalIgnoreCase);
            if (at < 0) tier = 4;
            else if (at == 0) tier = name.Length == word.Length ? 0 : name.LastIndexOf('.') == word.Length ? 1 : 2;
            else tier = IsWordStart(name, at) ? 3 : 4;
        }
        if ((index.Flags(entry) & EntryFlags.Clutter) != 0) tier += 2;
        var length = query.MainWord is null ? 0L : name.Length;
        return tier << 40 | length << 32 | (uint.MaxValue - index.Modified(entry));
    }

    private static bool IsWordStart(ReadOnlySpan<char> name, int at) =>
        !char.IsLetterOrDigit(name[at - 1]) || char.IsUpper(name[at]) && char.IsLower(name[at - 1]) || char.IsLetter(name[at]) && char.IsDigit(name[at - 1]);

    private static FoundItem Describe(VolumeIndex index, int entry)
    {
        var path = index.PathOf(entry);
        var name = index.Name(entry).ToString();
        var folder = path[..^name.Length];
        if (folder.Length > index.Root.Length) folder = folder[..^1];
        var flags = index.Flags(entry);
        return new FoundItem(name, folder, path, flags.HasFlag(EntryFlags.Folder), (flags & (EntryFlags.Hidden | EntryFlags.System)) != 0,
            index.Size(entry), FileTimes.ToLocal(index.Modified(entry)));
    }

    /// <summary>Ignores case and compares runs of digits as numbers, the way Explorer does.</summary>
    internal static int CompareNames(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                var first = Digits(a, ref i);
                var second = Digits(b, ref j);
                var order = first.Length != second.Length ? first.Length - second.Length : first.SequenceCompareTo(second);
                if (order != 0) return order;
                continue;
            }
            var difference = char.ToUpperInvariant(a[i++]) - char.ToUpperInvariant(b[j++]);
            if (difference != 0) return difference;
        }
        return a.Length - i - (b.Length - j);

        static ReadOnlySpan<char> Digits(ReadOnlySpan<char> text, ref int at)
        {
            var start = at;
            while (at < text.Length && char.IsAsciiDigit(text[at])) at++;
            return text[start..at].TrimStart('0');
        }
    }

    private sealed class HitComparer(VolumeIndex index, SearchOptions options) : IComparer<Hit>
    {
        private readonly int _direction = options.Descending ? -1 : 1;

        public int Compare(Hit a, Hit b)
        {
            var order = a.Key.CompareTo(b.Key) * _direction;
            if (order == 0 && options.Sort == SortBy.Folder) order = CompareFolders(index.Parent(a.Entry), index.Parent(b.Entry)) * _direction;
            if (order == 0) order = CompareNames(index.Name(a.Entry), index.Name(b.Entry)) * (options.Sort == SortBy.Name ? _direction : 1);
            return order != 0 ? order : a.Entry.CompareTo(b.Entry);
        }

        private int CompareFolders(int a, int b)
        {
            if (a == b) return 0;
            Span<char> first = stackalloc char[1024];
            Span<char> second = stackalloc char[1024];
            return CompareNames(first[..Math.Max(0, index.WritePath(a, first))], second[..Math.Max(0, index.WritePath(b, second))]);
        }
    }

    /// <summary>Keeps the best hits of one thread, cutting back to the limit each time the list doubles.</summary>
    private sealed class Worker(HitComparer comparer, int limit)
    {
        private bool _full;
        private Hit _worst;

        public PathBuffer Buffer { get; } = new();
        public List<Hit> Hits { get; } = [];
        public int Total { get; private set; }

        public void Add(Hit hit)
        {
            Total++;
            if (_full && comparer.Compare(hit, _worst) >= 0) return;
            Hits.Add(hit);
            if (Hits.Count < limit * 2) return;
            Hits.Sort(comparer);
            Hits.RemoveRange(limit, Hits.Count - limit);
            _worst = Hits[^1];
            _full = true;
        }
    }
}
