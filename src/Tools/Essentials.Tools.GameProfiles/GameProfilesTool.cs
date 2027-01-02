using System.IO;
using System.Windows.Threading;
using Essentials.Core;
using Essentials.Games;

namespace Essentials.Tools.GameProfiles;

/// <summary>Switches other tools to what the person saved for a game, and back. Everything here runs on the UI thread.</summary>
public sealed class GameProfilesTool : ITool
{
    // A game that restarts itself, for new graphics settings for example, should not flip everything twice.
    private static readonly TimeSpan PutBackAfter = TimeSpan.FromSeconds(4);

    private readonly DispatcherTimer _putBack = new() { Interval = PutBackAfter };
    private readonly List<RunningGame> _running = [];
    private IToolContext _context = null!;
    private Switcher? _switcher;
    private IDisposable? _watch;

    public string Id => "game-profiles";

    internal ProfileSettings Settings { get; private set; } = new();
    internal IOverlayForGames? Overlay { get; private set; }
    internal IVolumesForGames? Volumes { get; private set; }
    internal IClipsForGames? Clips { get; private set; }
    internal IWindowsForGames? Windows { get; private set; }

    /// <summary>Newest first.</summary>
    internal IReadOnlyList<RunningGame> Running => [.. Enumerable.Reverse(_running)];
    internal Playing? Game => _switcher?.Game;
    internal IReadOnlyList<string> Active => _switcher?.Active ?? [];
    internal string? Problem { get; private set; }

    internal event Action? Changed;

    public void Start(IToolContext context)
    {
        _context = context;
        Settings = context.Settings.Load<ProfileSettings>().Cleaned();
        GameWatcher.Shared.Log = context.Log;
        TellWatcher();
        _putBack.Tick += (_, _) => Update(now: true);
        // The other tools start after this one, so they can be found only once all of them have.
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, Connect);
    }

    public object CreateView() => new GameProfilesView(this);

    public void Stop()
    {
        _watch?.Dispose();
        _putBack.Stop();
        // Windows itself remembers app volumes, so these have to go back now. The rest ends with the app.
        Volumes?.End();
        _switcher = null;
    }

    private void Connect()
    {
        Overlay = _context.Find<IOverlayForGames>();
        Volumes = _context.Find<IVolumesForGames>();
        Clips = _context.Find<IClipsForGames>();
        Windows = _context.Find<IWindowsForGames>();
        var parts = new List<IPart>();
        if (Overlay is not null) parts.Add(new OverlayPart(Overlay));
        if (Volumes is not null) parts.Add(new VolumesPart(Volumes));
        if (Clips is not null) parts.Add(new ClipsPart(Clips));
        if (Windows is not null) parts.Add(new WindowsPart(Windows, SayProblem));
        _switcher = new Switcher(parts, (part, error) => _context.Log($"Could not change {part}", error));
        _watch = GameWatcher.Shared.Watch(OnStarted, OnQuit);
        Changed?.Invoke();
    }

    private void OnStarted(RunningGame game)
    {
        _running.Add(game);
        Update(now: true);
    }

    private void OnQuit(RunningGame game)
    {
        _running.Remove(game);
        Update(now: false);
    }

    private void SayProblem(string? problem)
    {
        Problem = problem;
        if (problem is not null) _context.Log(problem);
        Changed?.Invoke();
    }

    /// <summary>The newest game with a profile decides.</summary>
    private void Update(bool now)
    {
        _putBack.Stop();
        var (game, profile) = Running.Select(g => (Game: g, Profile: Settings.On ? Settings.Profiles.Find(p => p.Key == g.Key && p.On) : null)).FirstOrDefault(p => p.Profile is not null);
        if (profile is null && Game is not null && !now) _putBack.Start();
        else if (_switcher is not null)
        {
            var before = Game?.Key;
            _switcher.Apply(profile is null ? null : new Playing(game.Key, profile.Name, game.ExePath, game.ProcessId), profile);
            if (before != Game?.Key) _context.Log(Game is null ? "Put everything back" : $"Profile on: {Game.Name}");
        }
        Changed?.Invoke();
    }

    // ---- What the page does ----

    /// <summary>Saves, and changes at once what belongs to the game being played.</summary>
    internal void Save()
    {
        try { _context.Settings.Save(Settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _context.Log("Could not save settings", error); }
        TellWatcher();
        Update(now: true);
    }

    private void TellWatcher() => GameWatcher.Shared.SetChoices(
        Settings.Profiles.Select(p => new ChosenGame(p.Key, p.Name, p.ExePath)), Settings.NotGames.Select(n => n.Key));

    /// <summary>Adds a game, or returns the profile it has already.</summary>
    internal GameProfile Add(string key, string name, string exePath)
    {
        if (Settings.Profiles.Find(p => p.Key == key) is { } existing) return existing;
        var profile = new GameProfile { Key = key, Name = name, ExePath = exePath };
        Settings.Profiles.Add(profile);
        Settings.NotGames.RemoveAll(n => n.Key == key);
        Save();
        return profile;
    }

    internal void Remove(GameProfile profile)
    {
        Settings.Profiles.Remove(profile);
        Save();
    }

    internal void IsNotAGame(string key, string name)
    {
        Settings.Profiles.RemoveAll(p => p.Key == key);
        if (Settings.NotGames.All(n => n.Key != key)) Settings.NotGames.Add(new NotAGame { Key = key, Name = name });
        Save();
    }
}
