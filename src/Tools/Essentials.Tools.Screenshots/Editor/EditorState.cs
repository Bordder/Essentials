using System.Collections.Immutable;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.Screenshots;

/// <summary>Everything the person can change about a picture. The picture itself is never altered.</summary>
public sealed record EditorState(PixelRect Crop, ImmutableArray<Annotation> Marks)
{
    public int NextNumber => Marks.OfType<NumberAnnotation>().Select(n => n.Number).DefaultIfEmpty().Max() + 1;

    /// <summary>Draws in picture pixels. The screen and the saved file both use this, so they always match.</summary>
    public void Draw(DrawingContext dc, Shot shot)
    {
        dc.DrawImage(shot.Bitmap, new Rect(0, 0, shot.Width, shot.Height));
        // Blur comes first: it is made from the picture alone, so it would wipe out marks beneath it.
        foreach (var mark in Marks)
            if (IsSoft(mark)) mark.Draw(dc, shot);
        foreach (var mark in Marks)
            if (!IsSoft(mark)) mark.Draw(dc, shot);
    }

    /// <summary>The topmost mark at a point, or -1.</summary>
    public int Find(Point point, double reach)
    {
        for (var i = Marks.Length - 1; i >= 0; i--)
            if (!IsSoft(Marks[i]) && Marks[i].IsHit(point, reach)) return i;
        for (var i = Marks.Length - 1; i >= 0; i--)
            if (IsSoft(Marks[i]) && Marks[i].IsHit(point, reach)) return i;
        return -1;
    }

    private static bool IsSoft(Annotation mark) => mark is HideAnnotation { Style: not HideStyle.Block };

    /// <summary>The finished picture. It holds only the cropped part, with nothing left of what was hidden.</summary>
    public BitmapSource Render(Shot shot)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-Crop.X, -Crop.Y));
            Draw(dc, shot);
            dc.Pop();
        }
        var target = new RenderTargetBitmap(Crop.Width, Crop.Height, Shot.PlainDpi, Shot.PlainDpi, PixelFormats.Pbgra32);
        target.Render(visual);
        // Without this step a plain screenshot would be saved with a transparency channel it does not need.
        BitmapSource result = shot.Opaque ? new FormatConvertedBitmap(target, PixelFormats.Bgr24, null, 0) : target;
        result.Freeze();
        return result;
    }
}
