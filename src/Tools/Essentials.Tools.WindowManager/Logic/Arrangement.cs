namespace Essentials.Tools.WindowManager.Logic;

public sealed class SavedWindow
{
    public string App { get; set; } = "";
    public string Title { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximised { get; set; }
}

public sealed record OpenWindow(nint Handle, string App, string Title);

/// <summary>Where every window was at one moment.</summary>
public sealed class Arrangement
{
    public string Name { get; set; } = "";
    public List<SavedWindow> Windows { get; set; } = [];

    /// <summary>
    /// Finds the open window for each saved one, or null. Titles change with the open document,
    /// so an exact title comes first and any other window of the same app second.
    /// </summary>
    public static IReadOnlyList<nint?> Match(IReadOnlyList<SavedWindow> saved, IReadOnlyList<OpenWindow> open)
    {
        var result = new nint?[saved.Count];
        var free = open.ToList();
        foreach (var exact in (bool[])[true, false])
        {
            for (var i = 0; i < saved.Count; i++)
            {
                if (result[i] is not null) continue;
                var match = free.Find(w => string.Equals(w.App, saved[i].App, StringComparison.OrdinalIgnoreCase) && (!exact || w.Title == saved[i].Title));
                if (match is null) continue;
                result[i] = match.Handle;
                free.Remove(match);
            }
        }
        return result;
    }
}
