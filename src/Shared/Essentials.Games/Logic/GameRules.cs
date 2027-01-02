namespace Essentials.Games;

/// <summary>Decides from the path of a program whether it is a game, and which one.</summary>
public sealed class GameRules(
    IReadOnlyList<InstalledGame> installed, IReadOnlySet<string> knownToWindows, IReadOnlyList<ChosenGame> chosen, IReadOnlyCollection<string> ignored)
{
    // Programs that come along with games. A launcher is not the game, and the game starts after it.
    private static readonly string[] Helpers =
    [
        "launcher", "crash", "setup", "install", "redist", "dxwebsetup", "report", "helper", "cef", "webview", "anticheat", "battleye",
        "beservice", "start_protected_game", "config", "update", "patcher", "overlay",
    ];

    // Names that many games share, so the folder has to tell them apart.
    private static readonly string[] CommonNames = ["game", "client", "main", "start", "app", "launch", "play"];

    // Programs that Steam sells beside games.
    private static readonly string[] NotGames =
        ["Aseprite", "Blender", "Lossless Scaling", "OBS Studio", "Soundpad", "Steamworks Shared", "SteamVR", "wallpaper_engine"];

    // Games that no store lists, in folders with a fixed name.
    private static readonly (string Parent, string? Skip)[] Parents = [("XboxGames", "GameSave"), ("Riot Games", "Riot Client")];

    public static bool IsHelper(string exePath)
    {
        var name = NameOf(exePath);
        return Helpers.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase)) || name.StartsWith("unins", StringComparison.OrdinalIgnoreCase);
    }

    public GameMatch? Identify(string exePath)
    {
        var library = InLibrary(exePath);
        var key = library?.Key ?? KeyFor(exePath);
        var picked = chosen.FirstOrDefault(c => c.Key == key);
        if (picked is not null && (library is null || Same(picked.ExePath, exePath))) return new(key, picked.Name);
        if (ignored.Contains(key)) return null;
        if (IsHelper(exePath)) return null;
        if (library is not null) return NotGames.Contains(FolderName(library.Folder), StringComparer.OrdinalIgnoreCase) ? null : new(key, picked?.Name ?? library.Name);
        if (NameOf(exePath).Equals("RobloxPlayerBeta", StringComparison.OrdinalIgnoreCase)) return new(key, "Roblox");
        return knownToWindows.Contains(exePath) ? new(key, NameOf(exePath)) : null;
    }

    /// <summary>What a program is called in the lists of chosen and ignored games.</summary>
    public string KeyOf(string exePath) => InLibrary(exePath)?.Key ?? KeyFor(exePath);

    private InstalledGame? InLibrary(string exePath) =>
        installed.Where(g => g.Folder.Length > 3 && exePath.StartsWith(WithSlash(g.Folder), StringComparison.OrdinalIgnoreCase)).MaxBy(g => g.Folder.Length)
        ?? InKnownFolder(exePath);

    private static InstalledGame? InKnownFolder(string exePath)
    {
        var parts = exePath.Split('\\');
        foreach (var (parent, skip) in Parents)
        {
            var at = Array.FindIndex(parts, p => p.Equals(parent, StringComparison.OrdinalIgnoreCase));
            if (at < 0 || at + 2 >= parts.Length || parts[at + 1].Equals(skip, StringComparison.OrdinalIgnoreCase)) continue;
            return new("folder:" + parts[at + 1].ToLowerInvariant(), parts[at + 1], string.Join('\\', parts[..(at + 2)]));
        }
        return null;
    }

    /// <summary>The file name without its folder, because updates of some games, such as Roblox, change the folder.</summary>
    private static string KeyFor(string exePath)
    {
        var name = NameOf(exePath).ToLowerInvariant();
        return "exe:" + (CommonNames.Contains(name) ? FolderName(Parent(exePath)).ToLowerInvariant() + "\\" + name : name);
    }

    // Not the Path class, so that the rules for Windows paths can be tested anywhere.
    internal static string NameOf(string exePath)
    {
        var file = FolderName(exePath);
        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
    }

    private static string Parent(string path) => path.LastIndexOf('\\') is var at and > 0 ? path[..at] : "";
    private static string FolderName(string path) => path.TrimEnd('\\')[(path.TrimEnd('\\').LastIndexOf('\\') + 1)..];
    private static string WithSlash(string folder) => folder.TrimEnd('\\') + '\\';
    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
