namespace Essentials.Tools.AppLauncher;

public static class ItemMerger
{
    /// <summary>
    /// Joins the sources, best first. An app that an earlier source already has is dropped, but two apps
    /// with the same name in one source are both kept, because they may be different versions.
    /// </summary>
    public static IReadOnlyList<LaunchItem> Merge(IEnumerable<IReadOnlyList<LaunchItem>> sources)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<LaunchItem>();
        foreach (var source in sources)
        {
            var fresh = source.Where(i => IsUseful(i.Name) && !names.Contains(i.Name) && ids.Add(i.Id)).ToList();
            merged.AddRange(fresh);
            names.UnionWith(fresh.Select(i => i.Name));
        }
        return merged;
    }

    private static bool IsUseful(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && !name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)
        && !name.EndsWith(" Uninstall", StringComparison.OrdinalIgnoreCase);
}
