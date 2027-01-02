using System.Globalization;

namespace Essentials.Tools.AppLauncher;

/// <summary>Turns typed text into the rows to show, best first.</summary>
public static class Searcher
{
    public const int MaxResults = 9;
    private const double StrongMatch = 85;

    public static IReadOnlyList<SearchResult> Search(string query, IReadOnlyList<LaunchItem> items, UsageLog usage,
        LauncherSettings settings, DateTime now, CultureInfo culture, Func<string, string> expandVariables)
    {
        query = query.Trim();
        var hidden = settings.Hidden.Select(h => h.Id).ToHashSet();
        var shown = items.Where(i => !hidden.Contains(i.Id) && (settings.ShowWindowsSettings || i.Kind != ItemKind.Setting));
        if (query.Length == 0) return Favourites(shown, usage, settings, now);

        var results = shown.Select(item => Rate(item, query, usage, now)).OfType<SearchResult>()
            .OrderByDescending(r => r.Score).ThenBy(r => r.Item.Name.Length).ThenBy(r => r.Item.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxResults).ToList();

        if (Calculator.TryEvaluate(query, culture, out var answer))
        {
            // Windows lets people choose to have no separator at all.
            var separator = culture.NumberFormat.NumberGroupSeparator;
            var plain = separator.Length == 0 ? answer : answer.Replace(separator, "");
            results.Insert(0, Made(new("answer", answer, "Press Enter to copy", ItemKind.Answer, plain)));
        }
        else if (Address.FilePath(query, expandVariables) is { } path)
        {
            results.Insert(0, Made(new("file", path, "Open this file or folder", ItemKind.File, path) { Location = path }));
        }
        else if (Address.Web(query) is { } address)
        {
            var place = results.TakeWhile(r => r.Score >= StrongMatch).Count();
            results.Insert(place, Made(new("web", query, "Open in your browser", ItemKind.Web, address)));
        }

        var search = Address.Search(settings.WebSearch, query);
        var room = search is null ? MaxResults : MaxResults - 1;
        if (results.Count > room) results.RemoveRange(room, results.Count - room);
        if (search is not null)
            results.Add(Made(new("search", $"Search the web for \"{query}\"", settings.WebSearch.ToString(), ItemKind.Web, search)));
        return results;
    }

    private static List<SearchResult> Favourites(IEnumerable<LaunchItem> items, UsageLog usage, LauncherSettings settings, DateTime now)
    {
        var all = items.ToList();
        var pinned = settings.Pinned.Select(id => all.Find(i => i.Id == id)).OfType<LaunchItem>().ToList();
        var used = all.Except(pinned).Select(i => (Item: i, Weight: usage.Weight(i.Id, now))).Where(x => x.Weight > 0.05)
            .OrderByDescending(x => x.Weight).Select(x => x.Item);
        return [.. pinned.Concat(used).Take(MaxResults).Select(Made)];
    }

    private static SearchResult? Rate(LaunchItem item, string query, UsageLog usage, DateTime now)
    {
        var match = Matcher.Match(query, item.Name);
        var score = match?.Score ?? 0;
        // Keywords count for less than names, and vague matches in them only add noise.
        if (query.Length > 2 && item.Keywords.Length > 0 && Matcher.Match(query, item.Keywords) is { Score: > 70 } keyword && keyword.Score * 0.7 > score)
        {
            score = keyword.Score * 0.7;
            match = null;
        }
        if (score == 0) return null;

        score -= item.Kind switch { ItemKind.Setting => 8, ItemKind.Command => 5, ItemKind.Custom => -5, _ => 0 };
        if (Address.Scheme(item.Target) is "http" or "https" && item.Kind == ItemKind.App) score -= 15;
        var weight = usage.Weight(item.Id, now);
        score += 25 * weight / (weight + 3);
        if (usage.IsPickFor(item.Id, query)) score += 40;
        return new SearchResult(item, match?.Positions ?? [], score);
    }

    private static SearchResult Made(LaunchItem item) => new(item, [], 0);
}
