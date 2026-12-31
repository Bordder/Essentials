namespace Essentials.Tools.WindowManager.Logic;

/// <summary>
/// The three sizes of one window. Outer is what Windows moves and includes invisible borders for grabbing.
/// Visible is what you see. Content leaves out the title bar as well.
/// </summary>
public readonly record struct WindowMetrics(PixelRect Outer, PixelRect Visible, int ContentWidth, int ContentHeight);

public enum AnchorKind { Keep, Centre, Exact }

/// <summary>Where a window goes when its size changes.</summary>
public readonly record struct Anchor(AnchorKind Kind, int X, int Y)
{
    public static Anchor Keep => default;
    public static Anchor Centre => new(AnchorKind.Centre, 0, 0);
    public static Anchor At(int x, int y) => new(AnchorKind.Exact, x, y);
}

/// <summary>Works out the outer rectangle that Windows needs for what the person asked for.</summary>
public static class Placement
{
    public static PixelRect Visible(WindowMetrics now, PixelRect wanted) => PixelRect.FromEdges(
        wanted.X - (now.Visible.X - now.Outer.X),
        wanted.Y - (now.Visible.Y - now.Outer.Y),
        wanted.Right + (now.Outer.Right - now.Visible.Right),
        wanted.Bottom + (now.Outer.Bottom - now.Visible.Bottom));

    public static PixelRect Sized(WindowMetrics now, int width, int height, bool contentOnly, Anchor anchor, PixelRect workArea)
    {
        if (contentOnly)
        {
            width += now.Visible.Width - now.ContentWidth;
            height += now.Visible.Height - now.ContentHeight;
        }
        var wanted = anchor.Kind switch
        {
            AnchorKind.Exact => new PixelRect(anchor.X, anchor.Y, width, height),
            AnchorKind.Centre => new PixelRect(
                workArea.X + (workArea.Width - width) / 2, workArea.Y + (workArea.Height - height) / 2, width, height).SlideInto(workArea),
            _ => new PixelRect(now.Visible.X, now.Visible.Y, width, height).SlideInto(workArea),
        };
        return Visible(now, wanted);
    }

    /// <summary>Whether a drag is resizing: the size changes while the opposite edge stays still.</summary>
    public static bool IsResize(PixelRect start, PixelRect now) =>
        (start.Width, start.Height) != (now.Width, now.Height)
        && (start.X == now.X || start.Right == now.Right)
        && (start.Y == now.Y || start.Bottom == now.Bottom);

    /// <summary>Keeps a saved spot when enough of it can be seen, and otherwise moves it onto the nearest screen.</summary>
    public static PixelRect OntoScreens(PixelRect saved, IReadOnlyList<PixelRect> workAreas)
    {
        const int grip = 80;
        var titleBar = saved with { Height = Math.Min(saved.Height, 30) };
        if (workAreas.Count == 0 || workAreas.Any(area => area.OverlapWith(titleBar) >= grip * 10)) return saved;
        var nearest = workAreas.MinBy(area => area.DistanceTo(saved.X + saved.Width / 2, saved.Y + saved.Height / 2));
        return (saved with { Width = Math.Min(saved.Width, nearest.Width), Height = Math.Min(saved.Height, nearest.Height) }).SlideInto(nearest);
    }
}
