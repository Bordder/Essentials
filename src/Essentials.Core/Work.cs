namespace Essentials.Core;

/// <summary>
/// Work that closing the app would cut short, such as a recording. An update waits until there is none.
/// Wrap the work in <c>using (Work.Begin("Clips is recording"))</c>. Safe to call from any thread.
/// </summary>
public static class Work
{
    private static readonly List<Entry> Running = [];

    /// <summary>What is running, as the start of a sentence, or null when nothing is.</summary>
    public static string? Current { get { lock (Running) return Running.Count > 0 ? Running[0].What : null; } }

    public static IDisposable Begin(string what)
    {
        var entry = new Entry(what);
        lock (Running) Running.Add(entry);
        return entry;
    }

    private sealed class Entry(string what) : IDisposable
    {
        public string What => what;
        public void Dispose() { lock (Running) Running.Remove(this); }
    }
}
