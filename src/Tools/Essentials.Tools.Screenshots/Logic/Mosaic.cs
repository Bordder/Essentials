namespace Essentials.Tools.Screenshots;

/// <summary>
/// Hides part of a picture by averaging it into large cells. Blur draws the same cells smoothly, so blur
/// throws away as much detail as pixelate does. Neither is safe for text that must stay secret.
/// </summary>
public static class Mosaic
{
    public const int BytesPerPixel = 4;

    /// <summary>Returns one pixel for each cell of the area. Cells at the right and bottom may be partial.</summary>
    public static (byte[] Pixels, int Width, int Height) Average(byte[] source, int sourceWidth, PixelRect area, int cell)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cell, 1);
        var width = (area.Width + cell - 1) / cell;
        var height = (area.Height + cell - 1) / cell;
        var result = new byte[width * height * BytesPerPixel];
        var sums = new long[width * BytesPerPixel];
        for (var row = 0; row < height; row++)
        {
            Array.Clear(sums);
            var top = area.Y + row * cell;
            var bottom = Math.Min(top + cell, area.Bottom);
            for (var y = top; y < bottom; y++)
            {
                var from = (y * sourceWidth + area.X) * BytesPerPixel;
                for (var x = 0; x < area.Width; x++, from += BytesPerPixel)
                {
                    var to = x / cell * BytesPerPixel;
                    sums[to] += source[from];
                    sums[to + 1] += source[from + 1];
                    sums[to + 2] += source[from + 2];
                    sums[to + 3] += source[from + 3];
                }
            }
            for (var column = 0; column < width; column++)
            {
                var count = (Math.Min((column + 1) * cell, area.Width) - column * cell) * (bottom - top);
                for (var channel = 0; channel < BytesPerPixel; channel++)
                    result[(row * width + column) * BytesPerPixel + channel] = (byte)(sums[column * BytesPerPixel + channel] / count);
            }
        }
        return (result, width, height);
    }

    /// <summary>Softens the cells with a 1-2-1 filter in both directions, so they show no grid when enlarged.</summary>
    public static byte[] Soften(byte[] pixels, int width, int height)
    {
        var across = Filter(pixels, width, height, 1, 0);
        return Filter(across, width, height, 0, 1);
    }

    private static byte[] Filter(byte[] pixels, int width, int height, int dx, int dy)
    {
        var result = new byte[pixels.Length];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var here = Index(x, y);
            var before = Index(Math.Max(x - dx, 0), Math.Max(y - dy, 0));
            var after = Index(Math.Min(x + dx, width - 1), Math.Min(y + dy, height - 1));
            for (var channel = 0; channel < BytesPerPixel; channel++)
                result[here + channel] = (byte)((pixels[before + channel] + 2 * pixels[here + channel] + pixels[after + channel] + 2) / 4);
        }
        return result;

        int Index(int x, int y) => (y * width + x) * BytesPerPixel;
    }
}
