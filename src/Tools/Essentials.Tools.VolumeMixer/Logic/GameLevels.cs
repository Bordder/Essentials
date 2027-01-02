using Essentials.Core;

namespace Essentials.Tools.VolumeMixer;

/// <summary>
/// App volumes that hold while a game runs, and the ones to put back afterwards. Windows remembers an app's volume itself, so a
/// change outlives the app and even this program. What was there before is therefore kept until it could be put back, which for the
/// game itself is the next time it plays a sound.
/// </summary>
public sealed class GameLevels(IEnumerable<AppLevel> owed)
{
    private readonly List<AppLevel> _owed = [.. owed];
    private readonly HashSet<string> _done = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<AppLevel> _wanted = [];

    /// <summary>What still has to be put back.</summary>
    public IReadOnlyList<AppLevel> Owed => _owed;

    /// <summary>An app that should change has not played a sound yet.</summary>
    public bool IsWaiting => _wanted.Any(w => !_done.Any(d => Same(d, w.App)));

    public void Begin(IReadOnlyList<AppLevel> wanted)
    {
        _wanted = wanted;
        _done.Clear();
    }

    public void End() => Begin([]);

    /// <summary>What to change now, given the apps that have a volume now. Each app is set once, so the person can still move it.</summary>
    public IReadOnlyList<AppLevel> Look(IReadOnlyList<AppReading> apps)
    {
        var changes = new List<AppLevel>();
        foreach (var app in apps)
        {
            var key = app.App.Key;
            var before = _owed.Find(o => Same(o.App, key));
            if (_wanted.FirstOrDefault(w => Same(w.App, key)) is { } wanted)
            {
                if (!_done.Add(key)) continue;
                if (before is null) _owed.Add(new(key, app.App.FallbackName, app.Volume, app.Muted));
                changes.Add(wanted with { App = key });
            }
            else if (before is not null)
            {
                _owed.Remove(before);
                changes.Add(before with { App = key });
            }
        }
        return changes;
    }

    /// <summary>The same program, also when an update put it in another folder, as Discord and Roblox do.</summary>
    public static bool Same(string a, string b) =>
        a.Equals(b, StringComparison.OrdinalIgnoreCase)
        || a.Contains('\\') && b.Contains('\\') && a[(a.LastIndexOf('\\') + 1)..].Equals(b[(b.LastIndexOf('\\') + 1)..], StringComparison.OrdinalIgnoreCase);
}
