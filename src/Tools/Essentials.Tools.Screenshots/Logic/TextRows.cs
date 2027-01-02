namespace Essentials.Tools.Screenshots;

/// <summary>Words the reader found side by side, and where they are in the picture it was given.</summary>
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

    private static bool SameRow(List<TextLine> row, TextLine line) => row.All(other =>
        Math.Abs(other.Middle - line.Middle) < Math.Min(other.Height, line.Height) / 2
        && (other.Right <= line.X || line.Right <= other.X));
}
