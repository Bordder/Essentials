using System.IO;
using Microsoft.Win32;

namespace Essentials.Tools.AppLauncher;

/// <summary>Collects everything that can be opened. Slow on a cold disk, so it runs away from the UI thread.</summary>
internal static class ItemSources
{
    private const int FolderDepth = 3;
    private const int FolderLimit = 2000;

    public static IReadOnlyList<LaunchItem> Collect(IReadOnlyList<CustomShortcut> custom, IReadOnlyList<string> folders, Action<string, Exception?> log)
    {
        var installed = Try("installed apps", Shell.InstalledApps);
        if (installed.Count == 0)
        {
            installed = Try("Start menu", () => [.. Scan(Folder(Environment.SpecialFolder.StartMenu), 8), .. Scan(Folder(Environment.SpecialFolder.CommonStartMenu), 8)]);
        }
        return ItemMerger.Merge(
        [
            [.. custom.Select(c => c.ToItem())],
            Try("Steam games", () => SteamFolder() is { } steam ? GameLibraries.Steam(steam) : []),
            Try("Epic games", () => GameLibraries.Epic(Path.Combine(Folder(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests"))),
            installed,
            Try("desktop", () => [.. Scan(Folder(Environment.SpecialFolder.DesktopDirectory), 0), .. Scan(Folder(Environment.SpecialFolder.CommonDesktopDirectory), 0)]),
            .. folders.Select(folder => Try(folder, () => [.. Scan(folder, FolderDepth)])),
            BuiltIns.All,
        ]);

        IReadOnlyList<LaunchItem> Try(string name, Func<IReadOnlyList<LaunchItem>> read)
        {
            try { return read(); }
            catch (Exception error) { log($"Could not read {name}", error); return []; }
        }
    }

    private static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    private static IEnumerable<LaunchItem> Scan(string folder, int depth)
    {
        if (!Directory.Exists(folder)) return [];
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = depth > 0, MaxRecursionDepth = depth };
        return Directory.EnumerateFiles(folder, "*", options)
            .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".lnk" or ".url" or ".exe" or ".appref-ms")
            .Take(FolderLimit)
            .Select(file => new LaunchItem("file:" + file, Path.GetFileNameWithoutExtension(file), "App", ItemKind.App, file) { Location = file });
    }

    private static string? SteamFolder() =>
        (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string)?.Replace('/', '\\');
}
