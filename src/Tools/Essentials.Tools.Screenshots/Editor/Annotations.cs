using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Essentials.Tools.Screenshots;

/// <summary>
/// One mark on a picture, in picture pixels. Marks never change: editing makes a new one, so undo
/// only has to remember which marks there were.
/// </summary>
public abstract record Annotation(Color Colour, double Size)
{
    /// <summary>What the mark covers. Used to draw it, to click on it and to outline it.</summary>
    public abstract Geometry Outline { get; }
    public virtual Rect Bounds => Outline.Bounds;
    public abstract Annotation MovedBy(Vector by);

    /// <summary>Points the person can drag to reshape the mark.</summary>
    public virtual ImmutableArray<Point> Handles => [];
    public virtual Annotation WithHandle(int index, Point to) => this;
    public virtual void Draw(DrawingContext dc, Shot shot) => dc.DrawGeometry(Fill(Colour), null, Outline);

    /// <summary>True when the point is on the mark or within the given distance of it.</summary>
    public virtual bool IsHit(Point point, double reach) =>
        Outline.FillContains(point) || Outline.StrokeContains(new Pen(Brushes.Black, reach * 2), point);

    protected static Brush Fill(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    protected static Pen Line(Color colour, double width)
    {
        var pen = new Pen(Fill(colour), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>Black or white, whichever stands out from the colour.</summary>
    public static Color Contrast(Color colour) =>
        0.299 * colour.R + 0.587 * colour.G + 0.114 * colour.B > 150 ? Colors.Black : Colors.White;
}

/// <summary>A mark between two points.</summary>
public abstract record SpanAnnotation(Point Start, Point End, Color Colour, double Size) : Annotation(Colour, Size)
{
    public override Annotation MovedBy(Vector by) => this with { Start = Start + by, End = End + by };
    public abstract SpanAnnotation Dragged(Point to, bool straight);
    public abstract bool IsTooSmall { get; }
}

public record LineAnnotation(Point Start, Point End, Color Colour, double Size) : SpanAnnotation(Start, End, Colour, Size)
{
    public override Geometry Outline => new LineGeometry(Start, End).GetWidenedPathGeometry(Line(Colour, Size));
    public override ImmutableArray<Point> Handles => [Start, End];
    public override Annotation WithHandle(int index, Point to) => index == 0 ? this with { Start = to } : this with { End = to };
    public override bool IsTooSmall => (End - Start).Length < 3;

    /// <summary>With Shift the line keeps to steps of 45 degrees.</summary>
    public override SpanAnnotation Dragged(Point to, bool straight)
    {
        if (!straight) return this with { End = to };
        var line = to - Start;
        var angle = Math.Round(Math.Atan2(line.Y, line.X) / (Math.PI / 4)) * (Math.PI / 4);
        return this with { End = Start + new Vector(Math.Cos(angle), Math.Sin(angle)) * line.Length };
    }
}

public sealed record ArrowAnnotation(Point Start, Point End, Color Colour, double Size) : LineAnnotation(Start, End, Colour, Size)
{
    /// <summary>A shaft that widens towards the head. A short arrow gets a smaller head, not a head alone.</summary>
    public override Geometry Outline
    {
        get
        {
            var line = End - Start;
            var length = line.Length;
            if (length < 0.5) return new EllipseGeometry(Start, Size / 2, Size / 2);
            line /= length;
            var side = new Vector(-line.Y, line.X);
            var head = Math.Min(Size * 4.5, length * 0.6);
            var half = head * 0.48;
            var neck = End - line * head * 0.86;
            var shaft = Math.Min(Size / 2, half * 0.5);
            var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var draw = geometry.Open())
            {
                draw.BeginFigure(Start + side * shaft * 0.4, true, true);
                draw.PolyLineTo([neck + side * shaft, End - line * head + side * half, End,
                    End - line * head - side * half, neck - side * shaft, Start - side * shaft * 0.4], true, true);
            }
            geometry.Freeze();
            return geometry;
        }
    }

    public override void Draw(DrawingContext dc, Shot shot) =>
        dc.DrawGeometry(Fill(Colour), Line(Colour, Math.Max(1, Size * 0.2)), Outline);
}

/// <summary>A mark that fills a box, with a handle on each corner and side.</summary>
public abstract record BoxAnnotation(Point Start, Point End, Color Colour, double Size) : SpanAnnotation(Start, End, Colour, Size)
{
    public Rect Box => new(Start, End);
    public override Rect Bounds => Box;
    public override ImmutableArray<Point> Handles => Boxes.Handles(Box);
    public override bool IsTooSmall => Box.Width < 3 || Box.Height < 3;

    public override Annotation WithHandle(int index, Point to)
    {
        var (start, end) = Boxes.Drag(Box, index, to);
        return this with { Start = start, End = end };
    }

    /// <summary>With Shift the box is square.</summary>
    public override SpanAnnotation Dragged(Point to, bool straight)
    {
        if (!straight) return this with { End = to };
        var side = Math.Max(Math.Abs(to.X - Start.X), Math.Abs(to.Y - Start.Y));
        return this with { End = new Point(Start.X + (to.X < Start.X ? -side : side), Start.Y + (to.Y < Start.Y ? -side : side)) };
    }
}

/// <summary>Handles of a box, clockwise from the top left corner.</summary>
public static class Boxes
{
    public static ImmutableArray<Point> Handles(Rect box)
    {
        var x = box.X + box.Width / 2;
        var y = box.Y + box.Height / 2;
        return [box.TopLeft, new(x, box.Top), box.TopRight, new(box.Right, y), box.BottomRight, new(x, box.Bottom), box.BottomLeft, new(box.Left, y)];
    }

    /// <summary>The corners after a drag. They can swap sides, which turns the box over.</summary>
    public static (Point Start, Point End) Drag(Rect box, int handle, Point to)
    {
        double left = box.Left, top = box.Top, right = box.Right, bottom = box.Bottom;
        if (handle is 0 or 6 or 7) left = to.X;
        if (handle is 2 or 3 or 4) right = to.X;
        if (handle is 0 or 1 or 2) top = to.Y;
        if (handle is 4 or 5 or 6) bottom = to.Y;
        return (new Point(left, top), new Point(right, bottom));
    }
}

public sealed record ShapeAnnotation(bool Round, bool Filled, Point Start, Point End, Color Colour, double Size) : BoxAnnotation(Start, End, Colour, Size)
{
    private Geometry Shape => Round ? new EllipseGeometry(Box) : new RectangleGeometry(Box, Size, Size);
    public override Geometry Outline => Filled ? Shape : Shape.GetWidenedPathGeometry(Line(Colour, Size));

    public override void Draw(DrawingContext dc, Shot shot)
    {
        if (Filled) dc.DrawGeometry(Fill(Colour), null, Shape);
        else dc.DrawGeometry(null, Line(Colour, Size), Shape);
    }
}

public sealed record StrokeAnnotation(ImmutableArray<Point> Points, bool Highlight, Color Colour, double Size) : Annotation(Colour, Size)
{
    private const double HighlightWidth = 5;

    private Geometry Path
    {
        get
        {
            var geometry = new StreamGeometry();
            using (var draw = geometry.Open())
            {
                draw.BeginFigure(Points[0], false, false);
                if (Points.Length < 3) draw.LineTo(Points[^1], true, true);
                // Curves through the middle of each step hide the corners of a fast mouse.
                for (var i = 1; i < Points.Length - 1; i++)
                    draw.QuadraticBezierTo(Points[i], i == Points.Length - 2 ? Points[^1] : Points[i] + (Points[i + 1] - Points[i]) / 2, true, true);
            }
            geometry.Freeze();
            return geometry;
        }
    }

    private Pen Pen => Line(Highlight ? Color.FromArgb(100, Colour.R, Colour.G, Colour.B) : Colour, Highlight ? Size * HighlightWidth : Size);
    public override Geometry Outline => Path.GetWidenedPathGeometry(Pen);
    public override Rect Bounds => Path.GetRenderBounds(Pen);
    public override bool IsHit(Point point, double reach) => Path.StrokeContains(new Pen(Brushes.Black, Pen.Thickness + reach * 2), point);
    public override void Draw(DrawingContext dc, Shot shot) => dc.DrawGeometry(null, Pen, Path);
    public override Annotation MovedBy(Vector by) => this with { Points = [.. Points.Select(p => p + by)] };
}

public sealed record TextAnnotation(Point At, string Text, Color Colour, double Size) : Annotation(Colour, Size)
{
    public static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private FormattedText Layout => new(Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, Size, Brushes.Black, 1);
    public override Geometry Outline => new RectangleGeometry(Bounds);

    public override Rect Bounds
    {
        get
        {
            var layout = Layout;
            return new Rect(At, new Size(layout.WidthIncludingTrailingWhitespace, layout.Height));
        }
    }

    public override Annotation MovedBy(Vector by) => this with { At = At + by };

    /// <summary>The thin edge in the opposite shade keeps text readable on any picture.</summary>
    public override void Draw(DrawingContext dc, Shot shot)
    {
        var letters = Layout.BuildGeometry(At);
        dc.DrawGeometry(null, Line(Contrast(Colour), Math.Max(2, Size / 8)), letters);
        dc.DrawGeometry(Fill(Colour), null, letters);
    }
}

public sealed record NumberAnnotation(Point At, int Number, Color Colour, double Size) : Annotation(Colour, Size)
{
    public override Geometry Outline => new EllipseGeometry(At, Size, Size);
    public override Annotation MovedBy(Vector by) => this with { At = At + by };

    public override void Draw(DrawingContext dc, Shot shot)
    {
        dc.DrawEllipse(Fill(Colour), Line(Contrast(Colour), Math.Max(1.5, Size / 9)), At, Size, Size);
        var text = Number.ToString(CultureInfo.CurrentCulture);
        var layout = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextAnnotation.Face,
            Size * (text.Length < 3 ? 1.15 : 0.85), Fill(Contrast(Colour)), 1);
        dc.DrawText(layout, new Point(At.X - layout.Width / 2, At.Y - layout.Height / 2));
    }
}

public enum HideStyle { Blur, Pixelate, Block }

/// <summary>Covers part of the picture. Only Block removes everything that was there.</summary>
public sealed record HideAnnotation(HideStyle Style, Point Start, Point End, Color Colour, double Size) : BoxAnnotation(Start, End, Colour, Size)
{
    // The averaged picture is kept while the mark stays the same, because every mouse move redraws all marks.
    private (Shot Shot, PixelRect Area, int Cell, HideStyle Style, ImageSource Image)? _cache;

    public override Geometry Outline => new RectangleGeometry(Box);

    /// <summary>Whole pixels, so no sharp edge of the original shows through at the border.</summary>
    private PixelRect Area => PixelRect.FromEdges(
        (int)Math.Floor(Box.Left), (int)Math.Floor(Box.Top), (int)Math.Ceiling(Box.Right), (int)Math.Ceiling(Box.Bottom));

    public override void Draw(DrawingContext dc, Shot shot)
    {
        var area = Area.Intersect(shot.Bounds);
        if (area.IsEmpty) return;
        var target = new Rect(area.X, area.Y, area.Width, area.Height);
        if (Style == HideStyle.Block)
        {
            dc.DrawRectangle(Fill(Colour), null, target);
            return;
        }

        var cell = Math.Max(4, (int)Math.Round(Size));
        if (_cache is not { } cache || cache.Shot != shot || cache.Area != area || cache.Cell != cell || cache.Style != Style)
        {
            var (pixels, width, height) = Mosaic.Average(shot.Pixels, shot.Width, area, cell);
            if (Style == HideStyle.Blur) pixels = Mosaic.Soften(pixels, width, height);
            var small = new Shot(pixels, width, height, shot.Opaque).Bitmap;
            var drawing = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(drawing, Style == HideStyle.Blur ? BitmapScalingMode.Linear : BitmapScalingMode.NearestNeighbor);
            using (var draw = drawing.Open()) draw.DrawImage(small, new Rect(0, 0, width * cell, height * cell));
            var image = new DrawingImage(drawing);
            image.Freeze();
            _cache = cache = (shot, area, cell, Style, image);
        }
        dc.PushClip(new RectangleGeometry(target));
        dc.DrawImage(cache.Image, new Rect(area.X, area.Y, cache.Image.Width, cache.Image.Height));
        dc.Pop();
    }
}
