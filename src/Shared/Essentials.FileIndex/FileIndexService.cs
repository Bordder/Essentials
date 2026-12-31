namespace Essentials.FileIndex;

/// <summary>Keeps one session per chosen drive and searches all of them together.</summary>
public sealed class FileIndexService(string dataFolder, IChangeJournal? journal, Action<string, Exception?> log)
{
    private readonly Lock _gate = new();
    private DriveSession[] _sessions = [];

    /// <summary>Raised on a background thread.</summary>
    public event Action? Changed;

    public IReadOnlyList<DriveSession> Sessions => _sessions;

    public DriveSession? Session(string root) => _sessions.FirstOrDefault(s => s.Root.Equals(root, StringComparison.OrdinalIgnoreCase));

    /// <summary>Starts new drives and drops ones that are no longer chosen, along with their saved index.</summary>
    public void Configure(IEnumerable<string> roots, Exclusions exclusions)
    {
        lock (_gate)
        {
            var wanted = roots.Select(r => Path.TrimEndingDirectorySeparator(r) is var t && t.EndsWith(Path.DirectorySeparatorChar) ? t : t + Path.DirectorySeparatorChar)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var session in _sessions.Where(s => !wanted.Contains(s.Root, StringComparer.OrdinalIgnoreCase)))
            {
                session.Changed -= OnChanged;
                var file = FileFor(session.Root);
                _ = Task.Run(async () =>
                {
                    await session.DisposeAsync();
                    try { File.Delete(file); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { log($"Could not delete {file}", error); }
                });
            }
            var kept = _sessions.Where(s => wanted.Contains(s.Root, StringComparer.OrdinalIgnoreCase)).ToArray();
            foreach (var session in kept) session.SetExclusions(exclusions);
            var added = wanted.Where(r => kept.All(s => !s.Root.Equals(r, StringComparison.OrdinalIgnoreCase)))
                .Select(r => new DriveSession(r, FileFor(r), exclusions, journal, log)).ToArray();
            _sessions = [.. kept.Concat(added).OrderBy(s => s.Root, StringComparer.OrdinalIgnoreCase)];
            foreach (var session in added)
            {
                session.Changed += OnChanged;
                session.Start();
            }
        }
        OnChanged();
    }

    public SearchResult Search(Query query, SearchOptions options, CancellationToken stop) =>
        FileSearch.Run([.. _sessions.Where(s => s.State != DriveState.Offline).Select(s => s.Index).OfType<VolumeIndex>()], query, options, stop);

    /// <summary>Stops everything and saves. Gives up waiting after a while, because the app is closing.</summary>
    public void Stop(TimeSpan patience)
    {
        DriveSession[] sessions;
        lock (_gate) (sessions, _sessions) = (_sessions, []);
        Task.WaitAll([.. sessions.Select(s => Task.Run(async () => await s.DisposeAsync()))], patience);
    }

    private void OnChanged() => Changed?.Invoke();

    private string FileFor(string root)
    {
        var name = string.Concat(root.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_')).Trim('_');
        return Path.Combine(dataFolder, $"index-{(name.Length == 0 ? "root" : name)}.bin");
    }
}
