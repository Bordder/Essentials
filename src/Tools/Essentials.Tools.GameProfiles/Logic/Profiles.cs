using Essentials.Core;

namespace Essentials.Tools.GameProfiles;

public sealed class GameProfile
{
    /// <summary>In <see cref="Volumes"/>, the game itself. Its file can move, so its path is filled in when it starts.</summary>
    public const string TheGame = "the-game";

    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The program, when it is known. Empty for a game chosen from a library.</summary>
    public string ExePath { get; set; } = "";
    public bool On { get; set; } = true;

    public bool ChangeOverlay { get; set; }
    public bool OverlayOn { get; set; } = true;
    /// <summary>Null keeps the usual look.</summary>
    public string? OverlayLook { get; set; }

    public bool ChangeVolumes { get; set; }
    public List<AppLevel> Volumes { get; set; } = [];

    public bool ChangeClips { get; set; }
    public int ClipSeconds { get; set; } = 30;
    public bool TurnClippingOn { get; set; }

    public bool ChangeWindows { get; set; }
    public string Arrangement { get; set; } = "";

    /// <summary>What it changes, for the list.</summary>
    public string Summary
    {
        get
        {
            if (!On) return "Off";
            string[] parts = [.. new[] { (ChangeOverlay, "overlay"), (ChangeVolumes, "volumes"), (ChangeClips, "clips"), (ChangeWindows, "windows") }.Where(p => p.Item1).Select(p => p.Item2)];
            if (parts.Length == 0) return "Changes nothing yet";
            var text = string.Join(", ", parts);
            return char.ToUpperInvariant(text[0]) + text[1..];
        }
    }
}

public sealed class NotAGame
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class ProfileSettings
{
    public bool On { get; set; } = true;
    public List<GameProfile> Profiles { get; set; } = [];
    public List<NotAGame> NotGames { get; set; } = [];

    /// <summary>Puts values from a hand-edited file back in range.</summary>
    public ProfileSettings Cleaned()
    {
        Profiles = [.. (Profiles ?? []).Where(p => !string.IsNullOrEmpty(p?.Key)).DistinctBy(p => p.Key)];
        NotGames = [.. (NotGames ?? []).Where(n => !string.IsNullOrEmpty(n?.Key))];
        foreach (var profile in Profiles)
        {
            profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? profile.Key : profile.Name;
            profile.ExePath ??= "";
            profile.Arrangement ??= "";
            profile.ClipSeconds = Math.Clamp(profile.ClipSeconds, 3, 1200);
            profile.Volumes = [.. (profile.Volumes ?? []).Where(v => !string.IsNullOrEmpty(v?.App)).DistinctBy(v => v.App, StringComparer.OrdinalIgnoreCase)
                .Select(v => v with { Name = v.Name ?? v.App, Volume = Math.Clamp(v.Volume, 0, 1) })];
        }
        return this;
    }
}
