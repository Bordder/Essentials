namespace Essentials.Games;

/// <summary>A game that runs right now.</summary>
/// <param name="StartedAt">When its process started, in UTC.</param>
/// <param name="Key">The same for every run of this game, also after the game was updated or moved.</param>
public sealed record RunningGame(int ProcessId, string ExePath, string Name, DateTime StartedAt, string Key);

/// <summary>A game in a store's library.</summary>
/// <param name="Folder">Every program in here belongs to the game.</param>
public sealed record InstalledGame(string Key, string Name, string Folder);

/// <summary>A program the person said is a game.</summary>
public sealed record ChosenGame(string Key, string Name, string ExePath);

/// <summary>A program with an open window.</summary>
public sealed record OpenProgram(string ExePath, string Name);

public sealed record GameMatch(string Key, string Name);
