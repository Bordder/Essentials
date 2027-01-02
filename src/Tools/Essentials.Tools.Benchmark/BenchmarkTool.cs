using System.IO;
using Essentials.Core;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.Benchmark;

public sealed class BenchmarkSettings
{
    public string Shortcut { get; set; } = "Ctrl+Alt+B";
    public string Label { get; set; } = "";
    public int DelaySeconds { get; set; } = 3;

    /// <summary>Zero records until the person stops it.</summary>
    public int LengthSeconds { get; set; } = 60;
    public bool Sounds { get; set; } = true;

    /// <summary>Record every game from start to quit.</summary>
    public bool AfterGames { get; set; } = true;

    /// <summary>Show a card with the result when a game quits.</summary>
    public bool AfterGamesCard { get; set; } = true;

    /// <summary>Off, because Windows then asks every time Essentials starts.</summary>
    public bool AskForFpsAtStart { get; set; }

    /// <summary>Off until the person decides, as with the overlay.</summary>
    public bool FpsWithAntiCheat { get; set; }
}

public sealed class BenchmarkTool : ITool
{
    private IToolContext _context = null!;
    private IDisposable? _shortcut;

    public string Id => "benchmark";

    public BenchmarkSettings Settings { get; private set; } = new();
    public RunStore Store { get; private set; } = null!;
    public Recording Recording { get; private set; } = null!;
    public List<BenchmarkRun> Runs { get; private set; } = [];

    public SessionStore SessionStore { get; private set; } = null!;
    public SessionTracker Tracker { get; private set; } = null!;
    public FramePermission Permission { get; } = new();
    public List<GameSession> Sessions => _sessions ??= LoadSessions();
    private List<GameSession>? _sessions;
    private SessionCard? _card;

    /// <summary>The session the person asked to see from the card. The page takes it when it can.</summary>
    public GameSession? Wanted { get; set; }
    public event Action? SessionWanted;

    public void Start(IToolContext context)
    {
        _context = context;
        TelemetryService.Shared.Log = context.Log;
        Settings = context.Settings.Load<BenchmarkSettings>();
        Store = new RunStore(Path.Combine(context.DataFolder, "runs"));
        Recording = new Recording(Settings, Keep);
        SetShortcut(Settings.Shortcut);

        SessionStore = new SessionStore(Path.Combine(context.DataFolder, "sessions"));
        Tracker = new SessionTracker(Settings, SaveSession);
        Tracker.Finished += ShowCard;
        Tracker.Apply();
        if (Settings is { AfterGames: true, AskForFpsAtStart: true }) Permission.Ask();
    }

    public object CreateView()
    {
        if (Runs.Count == 0) Runs = [.. Store.Load(problem => _context.Log(problem))];
        return new BenchmarkPage(this);
    }

    public void Stop()
    {
        Recording.Cancel();
        Tracker.Stop();
        _card?.Close();
    }

    public void Save() => _context.Settings.Save(Settings);

    /// <summary>False when another program has the shortcut. The old one then stays.</summary>
    public bool SetShortcut(string text)
    {
        if (text.Length > 0 && _shortcut is not null && text == Settings.Shortcut) return true;
        IDisposable? registered = null;
        if (text.Length > 0 && (!Hotkey.TryParse(text, out var key) || (registered = _context.Hotkeys.TryRegister(key, Recording.Toggle)) is null)) return false;
        _shortcut?.Dispose();
        _shortcut = registered;
        Settings.Shortcut = text;
        return true;
    }

    public void Delete(BenchmarkRun run)
    {
        Store.Delete(run);
        Runs.Remove(run);
    }

    private void Keep(BenchmarkRun run)
    {
        if (Runs.Count == 0) Runs = [.. Store.Load(problem => _context.Log(problem))];
        Store.Save(run);
        Runs.Insert(0, run);
    }

    // ---- Sessions ----

    public void DeleteSession(GameSession session)
    {
        SessionStore.Delete(session);
        Sessions.Remove(session);
    }

    private List<GameSession> LoadSessions() => [.. SessionStore.Load(problem => _context.Log(problem))];

    private void SaveSession(GameSession session)
    {
        // One still running is on disk in case of a crash, but not in the list yet.
        if (!session.Interrupted)
        {
            var sessions = Sessions;
            sessions.RemoveAll(s => s.Id == session.Id);
            sessions.Insert(0, session);
        }
        try { SessionStore.Save(session); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _context.Log("Could not save a game's stats", error); }
    }

    private void ShowCard(GameSession session)
    {
        // Somebody who went straight on to the next game doesn't want a window over it.
        if (!Settings.AfterGamesCard || Tracker.Now.Count > 0) return;
        _card?.Close();
        var card = new SessionCard(session, SessionComparison.Before(session, Sessions));
        card.Opened += () =>
        {
            Wanted = session;
            _context.OpenPage();
            SessionWanted?.Invoke();
        };
        card.Closed += (_, _) => { if (_card == card) _card = null; };
        _card = card;
        card.Show();
    }
}
