namespace Essentials.Tools.AppLauncher;

/// <summary>What was opened, how often and how recently. It is one small file on this PC.</summary>
public sealed class UsageLog
{
    public const int MaxEntries = 400;
    private const double HalfLifeDays = 21;

    public sealed class Entry
    {
        public double Weight { get; set; }
        public DateTime Last { get; set; }
    }

    public Dictionary<string, Entry> Apps { get; set; } = [];

    /// <summary>The item chosen last for each typed text.</summary>
    public Dictionary<string, string> Picks { get; set; } = [];

    public void Record(string id, string query, DateTime now)
    {
        Apps[id] = new Entry { Weight = Weight(id, now) + 1, Last = now };
        if (Apps.Count > MaxEntries) Apps.Remove(Apps.Keys.Where(k => k != id).MinBy(k => Weight(k, now))!);

        query = Clean(query);
        if (query.Length == 0) return;
        Picks[query] = id;
        if (Picks.Count > MaxEntries) Picks.Remove(Picks.Where(p => p.Key != query).MinBy(p => Weight(p.Value, now)).Key);
    }

    /// <summary>One for each use, halving every three weeks, so old habits fade.</summary>
    public double Weight(string id, DateTime now) =>
        Apps.TryGetValue(id, out var entry)
            ? entry.Weight * Math.Pow(0.5, Math.Max(0, (now - entry.Last).TotalDays) / HalfLifeDays) : 0;

    public bool IsPickFor(string id, string query) => Picks.TryGetValue(Clean(query), out var pick) && pick == id;

    public void Forget(string id)
    {
        Apps.Remove(id);
        foreach (var query in Picks.Where(p => p.Value == id).Select(p => p.Key).ToList()) Picks.Remove(query);
    }

    private static string Clean(string query) => query.Trim().ToLowerInvariant();
}
