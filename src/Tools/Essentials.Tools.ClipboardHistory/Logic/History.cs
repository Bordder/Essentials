namespace Essentials.Tools.ClipboardHistory;

public enum EntryFilter { Everything, Text, Links, Pictures, Files, Pinned }

/// <summary>Everything that was copied, newest first. Pinned entries stay until the person deletes them.</summary>
public sealed class History(IEnumerable<Entry> saved)
{
    public const int MaxEntries = 2000;
    public const int MaxTextLength = 1_000_000;
    public const long MaxTotalText = 20_000_000;
    public const long MaxPictureBytes = 300_000_000;

    /// <summary>Password add-ons wipe the clipboard after 10 seconds to 5 minutes.</summary>
    private static readonly TimeSpan WipeTime = TimeSpan.FromMinutes(5.5);

    private readonly List<Entry> _entries = [.. saved.OrderByDescending(e => e.CopiedAt)];
    private string? _onClipboard;

    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>
    /// Adds a copy. Something copied before moves to the top instead and keeps its id, its pin and its formatting.
    /// Returns the entry as it is now in the list.
    /// </summary>
    public Entry Add(Entry entry, bool fromEssentials)
    {
        var index = _entries.FindIndex(e => e.Key == entry.Key);
        if (index >= 0)
        {
            var old = _entries[index];
            _entries.RemoveAt(index);
            entry = entry with
            {
                Id = old.Id,
                Pinned = old.Pinned,
                Html = entry.Html ?? old.Html,
                Rtf = entry.Rtf ?? old.Rtf,
                App = fromEssentials ? old.App : entry.App,
            };
        }
        _entries.Insert(0, entry);
        _onClipboard = entry.Id;
        return entry;
    }

    /// <summary>
    /// Call this when the clipboard was wiped. Password add-ons in browsers can't mark a password as private, but they
    /// wipe it soon after. So a copy from a browser that is wiped that soon is dropped. Returns what was dropped.
    /// </summary>
    public Entry? ForgetWiped(DateTime now)
    {
        var entry = _entries.Find(e => e.Id == _onClipboard);
        _onClipboard = null;
        if (entry is null || entry.Pinned || !CopyRules.IsBrowser(entry.App) || now - entry.CopiedAt > WipeTime) return null;
        _entries.Remove(entry);
        return entry;
    }

    /// <summary>Something that isn't in the history is on the clipboard now.</summary>
    public void ClipboardMovedOn() => _onClipboard = null;

    public bool Remove(string id) => _entries.RemoveAll(e => e.Id == id) > 0;

    public void SetPinned(string id, bool pinned)
    {
        var index = _entries.FindIndex(e => e.Id == id);
        if (index >= 0) _entries[index] = _entries[index] with { Pinned = pinned };
    }

    /// <summary>Removes everything that is not pinned.</summary>
    public IReadOnlyList<Entry> Clear() => TakeOut(e => !e.Pinned);

    /// <summary>Removes what is too old, and the oldest entries when there is too much.</summary>
    public IReadOnlyList<Entry> Trim(DateTime now, int keepDays)
    {
        var count = 0;
        long text = 0, pictures = 0;
        return TakeOut(e =>
        {
            if (e.Pinned) return false;
            if (keepDays > 0 && now - e.CopiedAt > TimeSpan.FromDays(keepDays)) return true;
            if (++count > MaxEntries) return true;
            if (e.Kind == EntryKind.Picture) return (pictures += e.PictureBytes) > MaxPictureBytes;
            return (text += e.Text.Length + ((e.Html?.Length ?? 0) + (e.Rtf?.Length ?? 0)) / 2) > MaxTotalText;
        });
    }

    private List<Entry> TakeOut(Func<Entry, bool> unwanted)
    {
        var removed = _entries.Where(unwanted).ToList(); // newest first, once each: Trim counts on that
        var ids = removed.Select(e => e.Id).ToHashSet();
        _entries.RemoveAll(e => ids.Contains(e.Id));
        return removed;
    }

    /// <summary>Entries that contain every word, newest first.</summary>
    public IReadOnlyList<Entry> Search(string query, EntryFilter filter = EntryFilter.Everything)
    {
        var words = Words(query);
        return _entries.Where(e => Fits(e, filter) && words.All(word => Matches(e, word))).ToList();
    }

    public static string[] Words(string query) => query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static bool Fits(Entry e, EntryFilter filter) => filter switch
    {
        EntryFilter.Text => e.Kind == EntryKind.Text,
        EntryFilter.Links => e.Kind == EntryKind.Link,
        EntryFilter.Pictures => e.Kind == EntryKind.Picture,
        EntryFilter.Files => e.Kind == EntryKind.Files,
        EntryFilter.Pinned => e.Pinned,
        _ => true,
    };

    private static bool Matches(Entry e, string word) =>
        e.Text.Contains(word, StringComparison.OrdinalIgnoreCase)
        || e.Files.Any(f => f.Contains(word, StringComparison.OrdinalIgnoreCase))
        || Describe.App(e.App).Contains(word, StringComparison.OrdinalIgnoreCase)
        // A picture has no words of its own.
        || e.Kind == EntryKind.Picture && word.Length > 2
            && new[] { "picture", "image", "screenshot", "photo" }.Any(w => w.StartsWith(word, StringComparison.OrdinalIgnoreCase));
}
