using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Essentials.Tools.AppLauncher;

/// <summary>
/// Installed Steam and Epic games, read from the text files those launchers keep. Games open through their own
/// launcher's link, the same as a desktop shortcut, so the launcher and any anti-cheat start normally.
/// </summary>
public static partial class GameLibraries
{
    // Steam lists its shared redistributables as if they were a game.
    private const string SteamworksShared = "228980";

    public static IReadOnlyList<LaunchItem> Steam(string steamFolder)
    {
        var games = new Dictionary<string, LaunchItem>();
        var list = ReadText(Path.Combine(steamFolder, "steamapps", "libraryfolders.vdf"));
        var libraries = PairPattern().Matches(list).Where(m => Key(m) == "path").Select(Value)
            .Prepend(steamFolder).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var library in libraries)
        {
            var apps = Path.Combine(library, "steamapps");
            foreach (var file in Files(apps, "appmanifest_*.acf"))
            {
                var values = new Dictionary<string, string>();
                foreach (System.Text.RegularExpressions.Match pair in PairPattern().Matches(ReadText(file))) values.TryAdd(Key(pair), Value(pair));
                if (!values.TryGetValue("appid", out var id) || !id.All(char.IsAsciiDigit) || id == SteamworksShared) continue;
                if (!values.TryGetValue("name", out var name)) continue;
                games.TryAdd(id, new LaunchItem("steam:" + id, name, "Steam game", ItemKind.Game, "steam://rungameid/" + id)
                {
                    Keywords = "steam game",
                    IconPath = SteamIcon(steamFolder, id),
                    Location = values.TryGetValue("installdir", out var folder) ? Path.Combine(apps, "common", folder) : null,
                });
            }
        }
        return [.. games.Values];
    }

    public static IReadOnlyList<LaunchItem> Epic(string manifestFolder)
    {
        var games = new List<LaunchItem>();
        foreach (var file in Files(manifestFolder, "*.item"))
        {
            try
            {
                using var json = JsonDocument.Parse(ReadText(file));
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                string Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

                var app = Text("AppName");
                var main = Text("MainGameAppName");
                if (app.Length == 0 || main.Length > 0 && main != app) continue; // An add-on, not a game.
                var link = Uri.EscapeDataString($"{Text("CatalogNamespace")}:{Text("CatalogItemId")}:{app}");
                var folder = Text("InstallLocation");
                games.Add(new LaunchItem("epic:" + app, Text("DisplayName"), "Epic game", ItemKind.Game,
                    $"com.epicgames.launcher://apps/{link}?action=launch&silent=true")
                {
                    Keywords = "epic game",
                    IconPath = folder.Length > 0 ? Path.Combine(folder, Text("LaunchExecutable")) : null,
                    Location = folder.Length > 0 ? folder : null,
                });
            }
            catch (JsonException) { } // Half-written while Epic updates. The next refresh reads it.
        }
        return games;
    }

    private static string? SteamIcon(string steamFolder, string id)
    {
        var cache = Path.Combine(steamFolder, "appcache", "librarycache");
        var old = Path.Combine(cache, id + "_icon.jpg");
        if (File.Exists(old)) return old;
        // Newer Steam versions name the icon by its hash, beside artwork with readable names.
        return Files(Path.Combine(cache, id), "*.jpg").FirstOrDefault(f => HashPattern().IsMatch(Path.GetFileName(f)));
    }

    private static string[] Files(string folder, string pattern)
    {
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static string ReadText(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file) : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    private static string Key(System.Text.RegularExpressions.Match pair) => pair.Groups[1].Value.ToLowerInvariant();
    private static string Value(System.Text.RegularExpressions.Match pair) => EscapePattern().Replace(pair.Groups[2].Value, "$1");

    [GeneratedRegex("\"((?:[^\"\\\\]|\\\\.)*)\"[ \\t]+\"((?:[^\"\\\\]|\\\\.)*)\"")]
    private static partial Regex PairPattern();

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex EscapePattern();

    [GeneratedRegex("^[0-9a-f]{40}\\.jpg$")]
    private static partial Regex HashPattern();
}
