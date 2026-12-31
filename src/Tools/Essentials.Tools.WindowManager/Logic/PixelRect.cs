namespace Essentials.Tools.WindowManager.Logic;

/// <summary>A rectangle in real screen pixels. Screens left of or above the main one have negative positions.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public static PixelRect FromEdges(int left, int top, int right, int bottom) => new(left, top, right - left, bottom - top);

    public long OverlapWith(PixelRect other)
    {
        long width = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        long height = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return width > 0 && height > 0 ? width * height : 0;
    }

    /// <summary>Squared distance to the nearest edge, or 0 inside.</summary>
    public long DistanceTo(int x, int y)
    {
        long dx = Math.Max(0, Math.Max(X - x, x - (Right - 1)));
        long dy = Math.Max(0, Math.Max(Y - y, y - (Bottom - 1)));
        return dx * dx + dy * dy;
    }

    /// <summary>Slides this inside the area. What does not fit lines up with the area's top left corner.</summary>
    public PixelRect SlideInto(PixelRect area) => this with
    {
        X = Math.Max(area.X, Math.Min(X, area.Right - Width)),
        Y = Math.Max(area.Y, Math.Min(Y, area.Bottom - Height)),
    };
}
