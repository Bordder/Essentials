namespace Essentials.ImageResizer;

/// <summary>Scale to Width by Height, then cut the middle CropWidth by CropHeight out of it.</summary>
public readonly record struct ResizePlan(int Width, int Height, int CropWidth, int CropHeight)
{
    public bool Scales(int width, int height) => Width != width || Height != height;
    public bool Crops => CropWidth != Width || CropHeight != Height;
}

public static class SizeMath
{
    public static ResizePlan Plan(int width, int height, SizePreset preset, bool onlyShrink, bool turnForPortrait)
    {
        double boxWidth = preset.Width, boxHeight = preset.Height;
        if (preset.Unit == SizeUnit.Percent)
        {
            if (boxWidth == 0) boxWidth = boxHeight;
            if (boxHeight == 0) boxHeight = boxWidth;
            return Whole(Limit(width * boxWidth / 100, width), Limit(height * boxHeight / 100, height));
        }

        if (turnForPortrait && boxWidth > 0 && boxHeight > 0 && width != height && boxWidth != boxHeight
            && width > height != boxWidth > boxHeight)
            (boxWidth, boxHeight) = (boxHeight, boxWidth);

        if (preset.Fit == FitMode.Stretch) return Whole(Limit(boxWidth, width), Limit(boxHeight, height));

        var scaleX = boxWidth > 0 ? boxWidth / width : double.PositiveInfinity;
        var scaleY = boxHeight > 0 ? boxHeight / height : double.PositiveInfinity;
        if (preset.Fit == FitMode.Fit)
        {
            var scale = Math.Min(scaleX, scaleY);
            if (onlyShrink) scale = Math.Min(scale, 1);
            return Whole(width * scale, height * scale);
        }

        // Fill. A box larger than the picture shrinks until it fits, so its shape survives without growing the picture.
        var cover = Math.Max(scaleX, scaleY);
        var shrink = onlyShrink && cover > 1 ? 1 / cover : 1;
        cover *= shrink;
        return new ResizePlan(Pixels(width * cover), Pixels(height * cover), Pixels(boxWidth * shrink), Pixels(boxHeight * shrink));

        double Limit(double wanted, int original) => onlyShrink ? Math.Min(wanted, original) : wanted;
    }

    private static ResizePlan Whole(double width, double height) =>
        new(Pixels(width), Pixels(height), Pixels(width), Pixels(height));

    private static int Pixels(double value) => Math.Max(1, (int)Math.Round(value, MidpointRounding.AwayFromZero));
}
