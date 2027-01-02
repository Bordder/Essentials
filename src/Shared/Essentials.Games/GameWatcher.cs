using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Essentials.Games.Windows;

namespace Essentials.Games;

/// <summary>
/// Tells tools when a game starts and quits. There is one for the whole app. It looks every two seconds while a tool listens, and
/// only at Windows' own lists of processes and windows, so games are never touched. Call it on the UI thread.
/// </summary>
public sealed class GameWatcher
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LibraryAge = TimeSpan.FromMinutes(1);

    public static GameWatcher Shared { get; } = new(Application.Current.Dispatcher);

    private sealed record Listener(Action<RunningGame> Started, Action<RunningGame> Quit);

    private readonly Dispatcher _ui;
    private readonly List<Listener> _listeners = [];
    private readonly HashSet<string> _logged = [];
    private CancellationTokenSource? _looking;
    private volatile Choices _choices = new([], []);

    private sealed record Choices(IReadOnlyList<ChosenGame> Chosen, IReadOnlyList<string> Ignored);

    private GameWatcher(Dispatcher ui) => _ui = ui;

    public Action<string, Exception?> Log { get; set; } = (_, _) => { };

    /// <summary>The games that run right now, newest first. Empty while nobody listens.</summary>
    public IReadOnlyList<RunningGame> Running { get; private set; } = [];

    /// <summary>
    /// Calls back on the UI thread until the result is disposed. Games that run already are reported as started too, either
    /// before this returns or soon after. Quit gets the same object as started. Alt-tab and minimising are not quitting.
    /// </summary>
    public IDisposable Watch(Action<RunningGame> started, Action<RunningGame> quit)
    {
        var listener = new Listener(started, quit);
        _listeners.Add(listener);
        if (_looking is null)
        {
            _looking = new CancellationTokenSource();
            var stop = _looking.Token;
            _ = Task.Run(() => LookAsync(stop));
        }
        else foreach (var game in Running.Reverse().ToArray()) Tell(started, game);
        return new Stopper(() =>
        {
            _listeners.Remove(listener);
            if (_listeners.Count > 0) return;
            _looking?.Cancel();
            _looking = null;
            Running = [];
        });
    }

    /// <summary>What the person decided: extra games, and the keys of programs that are not games.</summary>
    public void SetChoices(IEnumerable<ChosenGame> chosen, IEnumerable<string> ignored) => _choices = new([.. chosen], [.. ignored]);

    /// <summary>The games in the libraries of the stores. Reads files, so call it away from the UI thread.</summary>
    public IReadOnlyList<InstalledGame> Installed() => Libraries.Installed(LogOnce);

    /// <summary>Programs with a window right now, for choosing one by hand. Call it away from the UI thread.</summary>
    public IReadOnlyList<OpenProgram> Open() =>
        [.. WindowList.Read().Keys.Select(ProcessList.PathOf).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => !path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + '\\', StringComparison.OrdinalIgnoreCase))
            .Select(path => new OpenProgram(path, ProductName(path))).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The key and name for a program the person picks. Call it away from the UI thread.</summary>
    public ChosenGame Choose(string exePath)
    {
        var installed = Installed();
        var key = new GameRules(installed, new HashSet<string>(), [], []).KeyOf(exePath);
        return new ChosenGame(key, installed.FirstOrDefault(g => g.Key == key)?.Name ?? ProductName(exePath), exePath);
    }

    /// <summary>Read from the file on disk, not from the running program.</summary>
    public static string ProductName(string exePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            foreach (var text in new[] { info.ProductName, info.FileDescription })
                if (!string.IsNullOrWhiteSpace(text) && text.Trim().Length <= 60) return text.Trim();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return Path.GetFileNameWithoutExtension(exePath);
    }

    // ---- Away from the UI thread ----

    private async Task LookAsync(CancellationToken stop)
    {
        var tracker = new GameTracker();
        var session = Process.GetCurrentProcess().SessionId;
        var paths = new Dictionary<(int, DateTime), string?>();
        IReadOnlyList<InstalledGame> installed = [];
        IReadOnlySet<string> knownToWindows = new HashSet<string>();
        var readAt = DateTime.MinValue;

        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                try { LookOnce(); }
                catch (Exception error) when (error is not OperationCanceledException) { LogOnce("Could not look for games", error); }
            }
            while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { }

        void LookOnce()
        {
            var processes = ProcessList.Read();
            var windows = new List<SeenProcess>();
            var isNew = false;
            foreach (var (id, big) in WindowList.Read())
            {
                if (!processes.TryGetValue(id, out var process) || process.Session != session) continue;
                windows.Add(new(id, process.StartedAt, big));
                isNew |= paths.TryAdd((id, process.StartedAt), ProcessList.PathOf(id));
            }
            foreach (var old in paths.Keys.Where(k => !IsAlive(k.Item1, k.Item2)).ToArray()) paths.Remove(old);

            // A game can be installed at any time, so look again when a new program appears.
            if (isNew && DateTime.UtcNow - readAt > LibraryAge)
            {
                installed = Installed();
                knownToWindows = Libraries.KnownToWindows(LogOnce);
                readAt = DateTime.UtcNow;
            }

            var rules = new GameRules(installed, knownToWindows, _choices.Chosen, _choices.Ignored);
            var (quit, started) = tracker.Look(DateTime.UtcNow, windows, IsAlive, process =>
                paths.GetValueOrDefault((process.ProcessId, process.StartedAt)) is { } path && rules.Identify(path) is { } match
                    ? new RunningGame(process.ProcessId, path, NameOf(match, path), process.StartedAt, match.Key) : null);
            if (quit.Count + started.Count == 0) return;
            var running = tracker.Running;
            _ui.BeginInvoke(() => Publish(running, quit, started, stop));

            bool IsAlive(int id, DateTime startedAt) => processes.TryGetValue(id, out var p) && p.StartedAt == startedAt;
        }

        // Windows only knows the file, so its name inside the file is nicer.
        static string NameOf(GameMatch match, string path) =>
            match.Name == GameRules.NameOf(path) ? ProductName(path) : match.Name;
    }

    private void Publish(IReadOnlyList<RunningGame> running, IReadOnlyList<RunningGame> quit, IReadOnlyList<RunningGame> started, CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return;
        Running = running;
        foreach (var listener in _listeners.ToArray())
        {
            foreach (var game in quit) Tell(listener.Quit, game);
            foreach (var game in started) Tell(listener.Started, game);
        }
    }

    /// <summary>One tool that fails must not keep the news from the others.</summary>
    private void Tell(Action<RunningGame> callback, RunningGame game)
    {
        try { callback(game); }
        catch (Exception error) { Log($"A tool could not handle {game.Name}", error); }
    }

    private void LogOnce(string message, Exception? error)
    {
        lock (_logged) if (!_logged.Add(message + error?.Message)) return;
        Log(message, error);
    }

    private sealed class Stopper(Action stop) : IDisposable
    {
        private Action? _stop = stop;
        public void Dispose() => Interlocked.Exchange(ref _stop, null)?.Invoke();
    }
}
