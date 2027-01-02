namespace Essentials.FileIndex;

public enum DriveState { Starting, Scanning, Ready, Offline }

/// <summary>
/// Looks after the index of one drive: loads it, catches up on what changed while the app was closed, follows
/// changes as they happen, and saves it. One background task does all the changing.
/// </summary>
public sealed class DriveSession : IAsyncDisposable
{
    private const int MostWaiting = 200_000;
    private const long MostDiscarded = 32L << 20;
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan PositionEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan OfflineCheck = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RescanGap = TimeSpan.FromMinutes(5);

    private readonly string _file;
    private readonly IChangeJournal? _journal;
    private readonly Action<string, Exception?> _log;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly Lock _gate = new();
    private Dictionary<string, Change> _waiting = new(StringComparer.Ordinal);
    private bool _missedChanges;
    private bool _wantsScan;
    private bool _paused;
    private VolumeIndex? _replacement;
    private CancellationTokenSource? _scan;

    private volatile Exclusions _exclusions;
    private FileSystemWatcher? _watcher;
    private Task _loop = Task.CompletedTask;
    private int _savedVersion = -1;
    private bool _saveSoon;
    private bool _restartWatching;
    private bool _releaseSoon;
    private long _released;

    // A saved index says "correct up to here". _candidate becomes _safe once everything before it was applied.
    private JournalPosition _safe, _candidate, _replacementPosition;
    private DateTime _lastScan;

    public DriveSession(string root, string file, Exclusions exclusions, IChangeJournal? journal, Action<string, Exception?> log)
    {
        Root = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        _file = file;
        _exclusions = exclusions;
        _journal = journal;
        _log = log;
    }

    public string Root { get; }
    public DriveState State { get; private set; }

    /// <summary>What to search. It is null until there is something, and grows while the first scan runs.</summary>
    public VolumeIndex? Index { get; private set; }

    /// <summary>True while a whole scan runs, also when an older index can be searched meanwhile.</summary>
    public bool IsScanning { get; private set; }

    /// <summary>True while new files show up by themselves.</summary>
    public bool IsLive => _watcher is not null;

    /// <summary>Raised on a background thread when the state or the index changes.</summary>
    public event Action? Changed;

    public void Start() => _loop = Task.Factory.StartNew(() => RunAsync(_stop.Token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    /// <summary>Reads the whole drive again. The old index stays searchable meanwhile.</summary>
    public void Rescan()
    {
        lock (_gate) _wantsScan = true;
        _wake.Release();
    }

    /// <summary>
    /// Call before another process reads the drive. It stops a scan that is running, and holds changes back so
    /// that they can be applied to the new index. It asks the drive a question, so not for the UI thread.
    /// </summary>
    public void BeginReplace()
    {
        lock (_gate)
        {
            _paused = true;
            _scan?.Cancel();
        }
        _replacementPosition = _journal?.Current(Root) ?? default;
    }

    /// <summary>Hands over the new index, or null when that failed and the drive should be handled the normal way.</summary>
    public void EndReplace(VolumeIndex? index)
    {
        lock (_gate)
        {
            _paused = false;
            _replacement = index;
        }
        _wake.Release();
    }

    public void SetExclusions(Exclusions exclusions)
    {
        var changed = _exclusions.Folders.Except(exclusions.Folders, StringComparer.OrdinalIgnoreCase)
            .Concat(exclusions.Folders.Except(_exclusions.Folders, StringComparer.OrdinalIgnoreCase)).ToArray();
        _exclusions = exclusions;
        foreach (var folder in changed) Note(new Change(folder, true));
        if (changed.Length > 0) _saveSoon = true;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _wake.Release();
        await _loop.ConfigureAwait(false);
        _watcher?.Dispose();
    }

    // ---- The background task ----

    private async Task RunAsync(CancellationToken stop)
    {
        try
        {
            StartWatching();
            LoadSaved();
            if (Index is not null) CatchUp(stop);
            else lock (_gate) _wantsScan = true;

            var positionAt = DateTime.UtcNow;
            var savedAt = DateTime.UtcNow;
            while (true)
            {
                try
                {
                    if (State == DriveState.Offline) CheckIfBack();
                    else Work(stop);

                    var now = DateTime.UtcNow;
                    if (now - positionAt > PositionEvery && IsUpToDate())
                    {
                        // Watcher events arrive a moment late, so a position is only safe once a round has passed since.
                        _safe = _candidate;
                        _candidate = _journal?.Current(Root) ?? default;
                        positionAt = now;
                    }
                    if ((_saveSoon || now - savedAt > SaveEvery) && State == DriveState.Ready) { Save(); savedAt = now; }
                    ReleaseMemory();
                    Tell("round");
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _log($"Trouble with {Root}", error);
                }
                await _wake.WaitAsync(State == DriveState.Offline ? OfflineCheck : PositionEvery, stop).ConfigureAwait(false);
                await Task.Delay(Settle, stop).ConfigureAwait(false);
                while (_wake.CurrentCount > 0) await _wake.WaitAsync(stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { _log($"The index of {Root} stopped", error); }
        if (State == DriveState.Ready) Save();
    }

    private bool IsUpToDate()
    {
        lock (_gate) return State == DriveState.Ready && !_paused && !_missedChanges;
    }

    private void Work(CancellationToken stop)
    {
        if (_restartWatching)
        {
            _restartWatching = false;
            StopWatching();
            StartWatching();
        }

        bool scan, missed;
        VolumeIndex? replacement;
        lock (_gate)
        {
            if (_paused) return;
            (scan, _wantsScan) = (_wantsScan, false);
            (missed, _missedChanges) = (_missedChanges, false);
            (replacement, _replacement) = (_replacement, null);
        }

        if (replacement is not null)
        {
            _safe = _candidate = _replacementPosition;
            foreach (var folder in _exclusions.Folders) replacement.Remove(replacement.Find(folder));
            replacement.Sweep();
            Tell("replacement arrived");
            Index = replacement;
            _saveSoon = _releaseSoon = true;
            _lastScan = DateTime.UtcNow;
            SetState(DriveState.Ready);
        }
        else if (scan || Index is null || State == DriveState.Scanning) { if (!Scan(stop)) return; }
        else if (missed) CatchUp(stop);

        Dictionary<string, Change> changes;
        lock (_gate) (changes, _waiting) = (_waiting, new(StringComparer.Ordinal));
        if (changes.Count == 0 || Index is not { } index) return;
        var before = index.Version;
        IndexUpdater.Apply(index, changes.Values, _exclusions, stop);
        if (index.Version != before) Changed?.Invoke();
    }

    /// <summary>Returns false when another process took over.</summary>
    private bool Scan(CancellationToken stop)
    {
        CancellationToken either;
        lock (_gate)
        {
            if (_paused) { _wantsScan = true; return false; }
            _scan = CancellationTokenSource.CreateLinkedTokenSource(stop);
            either = _scan.Token;
        }
        var position = _journal?.Current(Root) ?? default;
        var index = new VolumeIndex(Root);
        var first = Index is null || State == DriveState.Scanning;
        if (first) Index = index;
        IsScanning = true;
        SetState(first ? DriveState.Scanning : DriveState.Ready);
        try
        {
            FolderScan.Run(index, 0, _exclusions, null, either);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            lock (_gate) _wantsScan = true; // for when the other process fails
            return false;
        }
        finally
        {
            lock (_gate) { _scan.Dispose(); _scan = null; }
            IsScanning = false;
        }
        if (!Directory.Exists(Root)) { GoOffline(); return false; }
        index.Trim();
        Index = index;
        _safe = _candidate = position;
        _saveSoon = _releaseSoon = true;
        _lastScan = DateTime.UtcNow;
        SetState(DriveState.Ready);
        return true;
    }

    /// <summary>Asks the journal what happened. If it can't say, only a new scan can.</summary>
    private void CatchUp(CancellationToken stop)
    {
        SetState(DriveState.Ready);
        var now = _journal?.Current(Root) ?? default;
        if (_journal?.Since(Root, _safe, stop) is { } changes)
        {
            IndexUpdater.Apply(Index!, changes, _exclusions, stop);
            _safe = _candidate = now;
            Changed?.Invoke();
        }
        else if (DateTime.UtcNow - _lastScan > RescanGap) Scan(stop);
        else lock (_gate) _missedChanges = true; // a very busy drive: try again later instead of scanning non-stop
    }

    /// <summary>
    /// Scanning and growing leave large arrays behind. .NET holds on to that memory long after it is free, and an
    /// ordinary collection does not change that: after a scan of a full drive the app kept about four times what
    /// the index needs. Only an aggressive collection gives it back. It pauses the app, so it runs only when a lot is waiting.
    /// </summary>
    private void Tell(string what)
    {
        var m = GC.GetGCMemoryInfo(GCKind.Any);
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var generations = string.Join("/", m.GenerationInfo.ToArray().Select(g => g.SizeAfterBytes >> 20));
        _log($"MEM {Root} {what}: managed {GC.GetTotalMemory(false) >> 20}, committed {m.TotalCommittedBytes >> 20}, gens {generations}, private {me.PrivateMemorySize64 >> 20}, threads {me.Threads.Count}, waiting {_waiting.Count}, index {Index?.Used}, gc {m.Index} {m.Generation} compacted {m.Compacted}", null);
    }

    private void ReleaseMemory()
    {
        if (State != DriveState.Ready || Index is not { } index) return;
        if (!_releaseSoon && index.Discarded - _released < MostDiscarded) return;
        _releaseSoon = false;
        _released = index.Discarded;
        Tell("before release");
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        Tell("after release");
    }

    private void SetState(DriveState state)
    {
        State = state;
        Changed?.Invoke();
    }

    // ---- Following changes ----

    private void StartWatching()
    {
        try
        {
            _watcher = new FileSystemWatcher(Root)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.Attributes,
            };
            _watcher.Created += (_, e) => Note(new Change(e.FullPath, true));
            _watcher.Deleted += (_, e) => Note(new Change(e.FullPath, true));
            _watcher.Changed += (_, e) => Note(new Change(e.FullPath, false));
            _watcher.Renamed += (_, e) => { Note(new Change(e.OldFullPath, true)); Note(new Change(e.FullPath, true)); };
            _watcher.Error += (_, e) =>
            {
                if (e.GetException() is not InternalBufferOverflowException)
                {
                    _log($"Lost sight of {Root}", e.GetException());
                    _restartWatching = true;
                }
                lock (_gate) _missedChanges = true;
                if (!Directory.Exists(Root)) GoOffline();
                _wake.Release();
            };
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            _log($"Could not follow changes on {Root}", error);
            StopWatching();
            if (!Directory.Exists(Root)) GoOffline();
        }
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private void Note(Change change)
    {
        // The app's own files change whenever the index is saved. Following those would never end.
        if (change.Path.StartsWith(_file, StringComparison.OrdinalIgnoreCase)) return;
        lock (_gate)
        {
            if (_waiting.Count >= MostWaiting)
            {
                _waiting.Clear();
                _missedChanges = true;
            }
            _waiting[change.Path] = _waiting.TryGetValue(change.Path, out var other) ? change with { Structural = change.Structural || other.Structural } : change;
        }
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    private void GoOffline() => SetState(DriveState.Offline);

    private void CheckIfBack()
    {
        if (!Directory.Exists(Root)) return;
        StopWatching();
        State = DriveState.Starting;
        StartWatching();
        if (State == DriveState.Offline) return;
        _lastScan = default;
        if (Index is null) lock (_gate) _wantsScan = true;
        else lock (_gate) _missedChanges = true;
        _wake.Release();
    }

    // ---- The saved index ----

    private void LoadSaved()
    {
        if (!File.Exists(_file)) return;
        try
        {
            using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
            var index = VolumeIndex.Load(stream, out _safe);
            if (!index.Root.Equals(Root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataIOException("The saved index is for another drive.");
            _candidate = _safe;
            _savedVersion = index.Version;
            Index = index;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            _log($"The saved index of {Root} can't be used, so the drive is scanned again", error);
        }
    }

    private void Save()
    {
        if (Index is not { } index || index.Version == _savedVersion && !_saveSoon) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temporary = _file + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)) index.Save(stream, _safe);
            File.Move(temporary, _file, overwrite: true);
            _savedVersion = index.Version;
            _saveSoon = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _saveSoon = false; // a full disk should not be tried again every second
            _log($"Could not save the index of {Root}", error);
        }
    }
}
