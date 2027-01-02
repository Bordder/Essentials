namespace Essentials.Tools.Screenshots;

/// <summary>Gets a picture ready for Windows' text reader, which misses small letters and text that touches an edge.</summary>
public static class TextPicture
{
    /// <summary>
    /// How much to enlarge, best first. Measured on Windows with text of 10 to 40 pixels in three fonts:
    /// three times gave the fewest mistakes. What the reader skips at one size, it often finds at another.
    /// </summary>
    public static readonly IReadOnlyList<double> Sizes = [3, 2, 4];

    public const int Margin = 24;
    /// <summary>Keeps a whole 4K screen from taking hundreds of megabytes. A smaller area is not affected.</summary>
    private const double MostPixels = 32_000_000;

    /// <summary>
    /// Returns the picture enlarged, or shrunk if it has to be, with a margin in the colour of its corner.
    /// Pixels are premultiplied BGRA, and see-through parts become white.
    /// </summary>
    public static (byte[] Pixels, int Width, int Height, double Scale) Prepare(byte[] source, int width, int height, int longestSide, double enlarge)
    {
        var scale = Math.Min(Math.Min(enlarge, Math.Sqrt(MostPixels / ((double)width * height))), (longestSide - 2.0 * Margin) / Math.Max(width, height));
        int innerWidth = Math.Max(1, (int)(width * scale)), innerHeight = Math.Max(1, (int)(height * scale));
        int fullWidth = innerWidth + 2 * Margin, fullHeight = innerHeight + 2 * Margin;
        var result = new byte[fullWidth * fullHeight * Mosaic.BytesPerPixel];

        Parallel.For(0, fullHeight, row =>
        {
            var inside = row >= Margin && row < Margin + innerHeight;
            var (top, bottom, down) = Between(row - Margin, scale, height);
            var at = row * fullWidth * Mosaic.BytesPerPixel;
            for (var column = 0; column < fullWidth; column++, at += Mosaic.BytesPerPixel)
            {
                result[at + 3] = 255;
                if (!inside || column < Margin || column >= Margin + innerWidth)
                {
                    for (var channel = 0; channel < 3; channel++) result[at + channel] = (byte)OnWhite(source, 0, channel);
                    continue;
                }
                var (left, right, across) = Between(column - Margin, scale, width);
                for (var channel = 0; channel < 3; channel++)
                {
                    var above = Mix(OnWhite(source, top * width + left, channel), OnWhite(source, top * width + right, channel), across);
                    var below = Mix(OnWhite(source, bottom * width + left, channel), OnWhite(source, bottom * width + right, channel), across);
                    result[at + channel] = (byte)Math.Round(Mix(above, below, down));
                }
            }
        });
        return (result, fullWidth, fullHeight, scale);
    }

    /// <summary>The two source pixels a new pixel lies between, and how far it is towards the second.</summary>
    private static (int First, int Second, double Part) Between(int position, double scale, int size)
    {
        var at = Math.Clamp((position + 0.5) / scale - 0.5, 0, size - 1);
        var first = (int)at;
        return (first, Math.Min(first + 1, size - 1), at - first);
    }

    private static double Mix(double first, double second, double part) => first + (second - first) * part;

    private static int OnWhite(byte[] pixels, int pixel, int channel)
    {
        var at = pixel * Mosaic.BytesPerPixel;
        return Math.Min(255, pixels[at + channel] + 255 - pixels[at + 3]);
    }
}
