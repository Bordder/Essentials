namespace Essentials.Tools.Screenshots;

/// <summary>Words the reader found side by side, and where they are in the picture.</summary>
public sealed record TextLine(IReadOnlyList<string> Words, double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Middle => Y + Height / 2;
}

/// <summary>
/// Windows reads a table one column at a time, which takes names apart from their values.
/// This puts the cells of a table back in rows, and leaves columns of ordinary sentences as they were read.
/// </summary>
public static class TextRows
{
    /// <summary>Cells of a table hold a few words. Two columns of an article hold more on each line.</summary>
    private const double WordsInACell = 3;
    private const double RowsWithSeveralCells = 0.75;

    /// <summary>Each row has one line, or several when they are cells of a table.</summary>
    public static IReadOnlyList<IReadOnlyList<TextLine>> Arrange(IReadOnlyList<TextLine> lines)
    {
        var rows = new List<List<TextLine>>();
        foreach (var line in lines.OrderBy(l => l.Middle))
        {
            if (rows.Count > 0 && SameRow(rows[^1], line)) rows[^1].Add(line);
            else rows.Add([line]);
        }
        var isTable = lines.Count > 0
            && lines.Average(l => l.Words.Count) <= WordsInACell
            && rows.Count(r => r.Count > 1) >= rows.Count * RowsWithSeveralCells;
        return isTable
            ? [.. rows.Select(r => r.OrderBy(l => l.X).ToArray())]
            : [.. lines.Select(l => new[] { l })];
    }

    /// <summary>
    /// Adds the lines of a second look that the first one skipped, each after the nearest line above it.
    /// Where both saw something, the first look stands.
    /// </summary>
    public static IReadOnlyList<TextLine> AddSkipped(IReadOnlyList<TextLine> first, IReadOnlyList<TextLine> second)
    {
        var all = first.ToList();
        foreach (var line in second)
        {
            if (all.Any(l => Overlap(l, line))) continue;
            var above = all.FindLastIndex(l => l.Middle < line.Middle && l.X < line.Right && line.X < l.Right);
            var place = above >= 0 ? above + 1 : all.FindIndex(l => l.Middle > line.Middle);
            all.Insert(place < 0 ? all.Count : place, line);
        }
        return all;
    }

    private static bool Overlap(TextLine a, TextLine b) =>
        a.X < b.Right && b.X < a.Right && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private static bool SameRow(List<TextLine> row, TextLine line) => row.All(other =>
        Math.Abs(other.Middle - line.Middle) < Math.Min(other.Height, line.Height) / 2
        && (other.Right <= line.X || line.Right <= other.X));
}
