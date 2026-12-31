namespace Essentials.Tools.WindowManager.Logic;

public enum SplitKind { None, Columns, Rows }

/// <summary>A zone as a share of the screen, from 0 to 1.</summary>
public readonly record struct Zone(double X, double Y, double Width, double Height);

/// <summary>
/// A layout is a screen that is cut in two again and again. That way zones always fill the screen,
/// never overlap, and moving a divider keeps everything around it lined up.
/// </summary>
public sealed class ZoneNode
{
    /// <summary>One zone per number key.</summary>
    public const int MaxZones = 9;

    /// <summary>The thinnest zone, as a share of the screen.</summary>
    public const double Smallest = 0.05;

    private const double Rounding = 1e-9;
    private static readonly double[] Common = [1 / 4d, 1 / 3d, 1 / 2d, 2 / 3d, 3 / 4d];

    public SplitKind Split { get; set; }

    /// <summary>Where the cut is, as a share of this part.</summary>
    public double At { get; set; } = 0.5;

    public ZoneNode? First { get; set; }
    public ZoneNode? Second { get; set; }

    private bool IsZone => Split == SplitKind.None || First is null || Second is null;

    public IReadOnlyList<Zone> Zones() => [.. Walk(new Zone(0, 0, 1, 1)).Where(p => p.Node.IsZone).Select(p => p.Area)];

    public IReadOnlyList<Divider> Dividers() =>
        [.. Walk(new Zone(0, 0, 1, 1)).Where(p => !p.Node.IsZone).Select(p => new Divider(p.Node, p.Area))];

    /// <summary>Cuts a zone in two at a share of that zone. False when there are nine already or it is too thin.</summary>
    public bool SplitZone(int index, SplitKind kind, double at)
    {
        var zones = Walk(new Zone(0, 0, 1, 1)).Where(p => p.Node.IsZone).ToArray();
        if (kind == SplitKind.None || zones.Length >= MaxZones || index < 0 || index >= zones.Length) return false;
        var (node, area) = zones[index];
        var extent = kind == SplitKind.Columns ? area.Width : area.Height;
        if (extent < 2 * Smallest - Rounding) return false;
        node.Split = kind;
        node.At = Math.Clamp(at, Smallest / extent, Math.Max(Smallest / extent, 1 - Smallest / extent));
        node.First = new ZoneNode();
        node.Second = new ZoneNode();
        return true;
    }

    /// <summary>Removes a zone. What was cut off from it takes its space.</summary>
    public bool RemoveZone(int index)
    {
        var zones = Walk(new Zone(0, 0, 1, 1)).Where(p => p.Node.IsZone).ToArray();
        if (index < 0 || index >= zones.Length) return false;
        var zone = zones[index].Node;
        var parent = Walk(default).Select(p => p.Node).FirstOrDefault(n => !n.IsZone && (n.First == zone || n.Second == zone));
        if (parent is null) return false;
        var kept = parent.First == zone ? parent.Second! : parent.First!;
        (parent.Split, parent.At, parent.First, parent.Second) = (kept.Split, kept.At, kept.First, kept.Second);
        return true;
    }

    /// <summary>The zones on a real screen, with the same gap between them and around them.</summary>
    public IReadOnlyList<PixelRect> PixelZones(PixelRect screen, int gap)
    {
        // Rounding each edge once, not each width, is what stops cracks between neighbours.
        var before = gap / 2;
        var after = gap - before;
        var width = screen.Width - gap;
        var height = screen.Height - gap;
        int EdgeX(double share) => screen.X + before + (int)Math.Round(share * width);
        int EdgeY(double share) => screen.Y + before + (int)Math.Round(share * height);
        return [.. Zones().Select(z => PixelRect.FromEdges(
            EdgeX(z.X) + after, EdgeY(z.Y) + after, EdgeX(z.X + z.Width) - before, EdgeY(z.Y + z.Height) - before))];
    }

    public ZoneNode Clone() => new() { Split = Split, At = At, First = First?.Clone(), Second = Second?.Clone() };

    /// <summary>Makes a layout from an edited or damaged settings file safe to use.</summary>
    public void Repair()
    {
        RepairCuts();
        if (HasThinZone()) foreach (var divider in Dividers()) divider.MoveTo(divider.Position);
        if (HasThinZone() || Zones().Count > MaxZones) BecomeZone();
    }

    private bool HasThinZone() => Zones().Any(z => z.Width < Smallest - Rounding || z.Height < Smallest - Rounding);

    /// <summary>Catches on halves, thirds and quarters, and otherwise on whole percents.</summary>
    public static double Magnet(double share)
    {
        foreach (var common in Common)
            if (Math.Abs(share - common) < 0.008) return common;
        return Math.Round(share, 2);
    }

    /// <summary>The thinnest zone in this part, as a share of this part.</summary>
    internal double ThinnestShare(SplitKind along) =>
        Walk(new Zone(0, 0, 1, 1)).Where(p => p.Node.IsZone).Min(p => along == SplitKind.Columns ? p.Area.Width : p.Area.Height);

    private void RepairCuts()
    {
        if (IsZone || !Enum.IsDefined(Split)) { BecomeZone(); return; }
        At = double.IsFinite(At) ? Math.Clamp(At, Smallest, 1 - Smallest) : 0.5;
        First!.RepairCuts();
        Second!.RepairCuts();
    }

    private void BecomeZone() => (Split, At, First, Second) = (SplitKind.None, 0.5, null, null);

    private IEnumerable<(ZoneNode Node, Zone Area)> Walk(Zone area)
    {
        yield return (this, area);
        if (IsZone) yield break;
        var (first, second) = Split == SplitKind.Columns
            ? (area with { Width = area.Width * At }, area with { X = area.X + area.Width * At, Width = area.Width * (1 - At) })
            : (area with { Height = area.Height * At }, area with { Y = area.Y + area.Height * At, Height = area.Height * (1 - At) });
        foreach (var part in First!.Walk(first)) yield return part;
        foreach (var part in Second!.Walk(second)) yield return part;
    }
}

/// <summary>A cut that can be dragged. Area is the part of the screen that it cuts.</summary>
public sealed record Divider(ZoneNode Node, Zone Area)
{
    public bool IsVertical => Node.Split == SplitKind.Columns;
    private double Start => IsVertical ? Area.X : Area.Y;
    private double Extent => IsVertical ? Area.Width : Area.Height;

    /// <summary>Where the cut is, as a share of the whole screen.</summary>
    public double Position => Start + Extent * Node.At;

    /// <summary>Moves the cut to a share of the whole screen, and stops before any zone gets too thin.</summary>
    public void MoveTo(double position)
    {
        var low = ZoneNode.Smallest / Node.First!.ThinnestShare(Node.Split) / Extent;
        var high = 1 - ZoneNode.Smallest / Node.Second!.ThinnestShare(Node.Split) / Extent;
        if (low <= high) Node.At = Math.Clamp((position - Start) / Extent, low, high);
    }
}
