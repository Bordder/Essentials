namespace Essentials.Core;

// What a tool lets a game profile change while a game runs. Everything is called on the UI thread. Begin again replaces what the last
// Begin asked for, and End puts back what was there before the first one. None of it is saved as the tool's own settings, so what the
// person set up survives a crash in the middle of a game.

public interface IOverlayForGames
{
    /// <summary>How the overlay looks now, as text that only the overlay understands.</summary>
    string Look { get; }

    /// <summary>A saved look in a few words, or null when it can't be read.</summary>
    string? Describe(string look);

    /// <summary>Whether Windows still has to allow the frame rate that this look (or the usual one) shows.</summary>
    bool NeedsPermission(string? look);

    /// <summary>Makes Windows ask now, so that it does not ask on top of a game.</summary>
    void AskPermission();

    /// <param name="look">Null keeps the usual look.</param>
    void Begin(string game, bool on, string? look);
    void End();
}

/// <param name="App">How the mixer recognises the app.</param>
/// <param name="Volume">From 0 to 1.</param>
public sealed record AppLevel(string App, string Name, double Volume, bool Muted);

public interface IVolumesForGames
{
    Task<IReadOnlyList<AppLevel>> AppsWithSoundAsync();
    void Begin(IReadOnlyList<AppLevel> levels);
    void End();
}

public interface IClipsForGames
{
    int UsualSeconds { get; }

    /// <param name="seconds">Null keeps the usual length.</param>
    void Begin(string game, int? seconds, bool turnOn);
    void End();
}

public interface IWindowsForGames
{
    IReadOnlyList<string> Arrangements { get; }

    /// <summary>Saves where the windows are now and returns the name it got, or null when no window is open.</summary>
    string? SaveArrangement(string name);

    /// <summary>Moves the other windows. The game's own are never touched. Returns what went wrong, or null.</summary>
    Task<string?> BeginAsync(string arrangement, int gameProcess);
    Task EndAsync();
}
