namespace Essentials.Tools.Screenshots;

/// <summary>A rectangle in whole physical pixels. The right and bottom edges are not part of it.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static PixelRect FromEdges(int left, int top, int right, int bottom) => new(left, top, right - left, bottom - top);

    /// <summary>The rectangle between two pixels a mouse drag touched. Both pixels are part of it.</summary>
    public static PixelRect FromDrag(int x1, int y1, int x2, int y2) =>
        FromEdges(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2) + 1, Math.Max(y1, y2) + 1);

    /// <summary>The nearest whole pixels to two corners in any order.</summary>
    public static PixelRect Round(double x1, double y1, double x2, double y2) => FromEdges(
        (int)Math.Round(Math.Min(x1, x2)), (int)Math.Round(Math.Min(y1, y2)),
        (int)Math.Round(Math.Max(x1, x2)), (int)Math.Round(Math.Max(y1, y2)));

    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    public PixelRect Offset(int dx, int dy) => this with { X = X + dx, Y = Y + dy };

    public PixelRect Intersect(PixelRect other)
    {
        var result = FromEdges(Math.Max(X, other.X), Math.Max(Y, other.Y), Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));
        return result.IsEmpty ? default : result;
    }

    /// <summary>Moves the rectangle inside the outer one without changing its size, where it fits.</summary>
    public PixelRect MoveInside(PixelRect outer) => this with
    {
        X = Math.Max(outer.X, Math.Min(X, outer.Right - Width)),
        Y = Math.Max(outer.Y, Math.Min(Y, outer.Bottom - Height)),
    };
}
