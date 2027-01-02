namespace Essentials.Games;

/// <summary>A process that has a window big enough to play in, or any window at all.</summary>
public readonly record struct SeenProcess(int ProcessId, DateTime StartedAt, bool BigWindow);

/// <summary>Turns one look at the PC after another into games that start and quit.</summary>
public sealed class GameTracker
{
    /// <summary>
    /// Some games, such as Roblox, stay in the background without a window after they are closed. A game may also lose its window
    /// for a moment while it switches to full screen, so this waits.
    /// </summary>
    public static readonly TimeSpan WindowlessLimit = TimeSpan.FromSeconds(20);

    private sealed class Tracked(RunningGame game, DateTime seen)
    {
        public RunningGame Game => game;
        public DateTime WindowSeen { get; set; } = seen;
    }

    private readonly List<Tracked> _running = [];

    /// <summary>Newest first.</summary>
    public IReadOnlyList<RunningGame> Running => [.. _running.Select(t => t.Game).Reverse()];

    /// <param name="windows">The processes that have a window. A minimised one counts.</param>
    /// <param name="isAlive">Whether this very process still runs. Windows uses process ids again.</param>
    /// <param name="identify">The game a process is, or null.</param>
    public (IReadOnlyList<RunningGame> Quit, IReadOnlyList<RunningGame> Started) Look(
        DateTime now, IReadOnlyCollection<SeenProcess> windows, Func<int, DateTime, bool> isAlive, Func<SeenProcess, RunningGame?> identify)
    {
        var quit = new List<RunningGame>();
        foreach (var tracked in _running.ToArray())
        {
            var game = tracked.Game;
            var process = windows.FirstOrDefault(w => w.ProcessId == game.ProcessId && w.StartedAt == game.StartedAt);
            if (process.ProcessId != 0) tracked.WindowSeen = now;
            var stillThere = isAlive(game.ProcessId, game.StartedAt) && now - tracked.WindowSeen < WindowlessLimit;
            // The person can say at any time that this is not a game.
            if (stillThere && (process.ProcessId == 0 || identify(process)?.Key == game.Key)) continue;
            _running.Remove(tracked);
            quit.Add(game);
        }

        var started = new List<RunningGame>();
        foreach (var process in windows.Where(w => w.BigWindow).OrderBy(w => w.StartedAt))
        {
            if (_running.Any(t => t.Game.ProcessId == process.ProcessId) || identify(process) is not { } game) continue;
            if (_running.Any(t => t.Game.Key == game.Key)) continue; // a second window of the same game
            _running.Add(new(game, now));
            started.Add(game);
        }
        return (quit, started);
    }
}
