using Essentials.Core;

namespace Essentials.Tools.GameProfiles;

/// <summary>A game that runs and has a profile.</summary>
public sealed record Playing(string Key, string Name, string ExePath, int ProcessId);

public sealed record OverlayWish(bool On, string? Look);
public sealed record ClipsWish(int Seconds, bool TurnOn);
public sealed record WindowsWish(string Arrangement);

/// <summary>One thing a profile can change. A wish that is null means: put it back.</summary>
public interface IPart
{
    string Name { get; }

    /// <summary>What the profile asks for. Two wishes that are equal need no second change.</summary>
    object? Wish(GameProfile profile, Playing game);
    void Begin(Playing game, object wish);
    void End();
}

/// <summary>Carries out the profile of the game being played, and puts everything back after it.</summary>
public sealed class Switcher(IReadOnlyList<IPart> parts, Action<string, Exception> log)
{
    private readonly Dictionary<IPart, object> _active = [];

    public Playing? Game { get; private set; }

    /// <summary>What is changed right now, in words.</summary>
    public IReadOnlyList<string> Active => [.. parts.Where(_active.ContainsKey).Select(p => p.Name)];

    /// <summary>Makes the PC match this game and profile. Only what differs from now is touched, so this can be called at any time.</summary>
    public void Apply(Playing? game, GameProfile? profile)
    {
        var other = game?.ProcessId != Game?.ProcessId || game?.Key != Game?.Key;
        Game = profile is null ? null : game;
        foreach (var part in parts)
        {
            var wish = Game is null ? null : part.Wish(profile!, Game);
            var now = _active.GetValueOrDefault(part);
            if (wish is null && now is null || !other && Equals(wish, now)) continue;
            try
            {
                if (wish is null)
                {
                    _active.Remove(part);
                    part.End();
                }
                else
                {
                    _active[part] = wish;
                    part.Begin(Game!, wish);
                }
            }
            catch (Exception error) { log(part.Name, error); } // the others still have to change
        }
    }
}

/// <summary>A list that is equal to another one with the same contents.</summary>
public sealed class VolumesWish(IReadOnlyList<AppLevel> levels)
{
    public IReadOnlyList<AppLevel> Levels => levels;
    public override bool Equals(object? other) => other is VolumesWish wish && wish.Levels.SequenceEqual(levels);
    public override int GetHashCode() => levels.Count;
}
