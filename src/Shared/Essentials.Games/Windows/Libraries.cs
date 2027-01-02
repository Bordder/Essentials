using System.IO;
using Essentials.Tools.AppLauncher;
using Microsoft.Win32;

namespace Essentials.Games.Windows;

/// <summary>The games the stores have installed, and the programs Windows itself lists as games.</summary>
internal static class Libraries
{
    public static IReadOnlyList<InstalledGame> Installed(Action<string, Exception?> log) =>
    [
        .. Try("Steam games", () => SteamFolder() is { } steam ? From(GameLibraries.Steam(steam)) : [], log),
        .. Try("Epic games", () => From(GameLibraries.Epic(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests"))), log),
        .. Try("GOG games", () => FromRegistry(@"SOFTWARE\WOW6432Node\GOG.com\Games", "gog", "path", "gameName"), log),
        .. Try("Ubisoft games", () => FromRegistry(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs", "ubisoft", "InstallDir", null), log),
    ];

    /// <summary>Full paths of programs that Windows' Game Bar has recognised as a game.</summary>
    public static IReadOnlySet<string> KnownToWindows(Action<string, Exception?> log) =>
        Try<string>("Windows' list of games", () =>
        {
            using var list = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            return [.. Children(list).Select(k => k.GetValue("MatchedExeFullPath") as string).OfType<string>()];
        }, log).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<InstalledGame> From(IReadOnlyList<LaunchItem> items) =>
        [.. items.Where(i => i.Location is not null).Select(i => new InstalledGame(i.Id, i.Name, i.Location!.Replace('/', '\\')))];

    private static IReadOnlyList<InstalledGame> FromRegistry(string place, string store, string folderValue, string? nameValue)
    {
        using var list = Registry.LocalMachine.OpenSubKey(place);
        return [.. Children(list).Select(key =>
        {
            var folder = (key.GetValue(folderValue) as string)?.Replace('/', '\\').TrimEnd('\\') ?? "";
            var name = nameValue is null ? null : key.GetValue(nameValue) as string;
            return new InstalledGame($"{store}:{key.Name[(key.Name.LastIndexOf('\\') + 1)..]}", name ?? Path.GetFileName(folder), folder);
        }).Where(g => g.Folder.Length > 0)];
    }

    private static IEnumerable<RegistryKey> Children(RegistryKey? list)
    {
        foreach (var name in list?.GetSubKeyNames() ?? [])
        {
            using var key = list!.OpenSubKey(name);
            if (key is not null) yield return key;
        }
    }

    private static string? SteamFolder() =>
        (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string)?.Replace('/', '\\');

    private static IReadOnlyList<T> Try<T>(string what, Func<IReadOnlyList<T>> read, Action<string, Exception?> log)
    {
        try { return read(); }
        catch (Exception error) { log($"Could not read {what}", error); return []; }
    }
}
