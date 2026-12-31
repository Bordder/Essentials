using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.Screenshots;

/// <summary>A picture in memory: its pixels for the blur, and the same pixels as a bitmap for drawing.</summary>
public sealed class Shot
{
    public const double PlainDpi = 96;

    public Shot(byte[] pixels, int width, int height, bool opaque)
    {
        Pixels = pixels;
        Width = width;
        Height = height;
        Opaque = opaque;
        Bitmap = BitmapSource.Create(width, height, PlainDpi, PlainDpi,
            opaque ? PixelFormats.Bgr32 : PixelFormats.Pbgra32, null, pixels, width * Mosaic.BytesPerPixel);
        Bitmap.Freeze();
    }

    public byte[] Pixels { get; }
    public int Width { get; }
    public int Height { get; }
    public bool Opaque { get; }
    public BitmapSource Bitmap { get; }
    public PixelRect Bounds => new(0, 0, Width, Height);

    public Shot Crop(PixelRect area)
    {
        if (area == Bounds) return this;
        var stride = area.Width * Mosaic.BytesPerPixel;
        var pixels = new byte[stride * area.Height];
        for (var y = 0; y < area.Height; y++)
            Buffer.BlockCopy(Pixels, ((area.Y + y) * Width + area.X) * Mosaic.BytesPerPixel, pixels, y * stride, stride);
        return new Shot(pixels, area.Width, area.Height, Opaque);
    }

    public Color ColourAt(int x, int y)
    {
        var at = (y * Width + x) * Mosaic.BytesPerPixel;
        return Color.FromRgb(Pixels[at + 2], Pixels[at + 1], Pixels[at]);
    }

    public static Shot From(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        var stride = converted.PixelWidth * Mosaic.BytesPerPixel;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(new Int32Rect(0, 0, converted.PixelWidth, converted.PixelHeight), pixels, stride, 0);
        var opaque = true;
        for (var i = 3; i < pixels.Length && opaque; i += Mosaic.BytesPerPixel) opaque = pixels[i] == 255;
        return new Shot(pixels, converted.PixelWidth, converted.PixelHeight, opaque);
    }

    /// <summary>
    /// The file's bytes in memory. Given an open file, Windows' picture reader keeps it mapped for a while,
    /// and saving over that file then fails.
    /// </summary>
    public static MemoryStream OpenCopy(string path) => new(File.ReadAllBytes(path), writable: false);

    /// <summary>Reads a picture file fully, turned the way its camera data says, and leaves the file unlocked.</summary>
    public static Shot Load(string path)
    {
        using var file = OpenCopy(path);
        var frame = BitmapFrame.Create(file, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        var turn = (frame.Metadata as BitmapMetadata) is { } data && data.ContainsQuery("System.Photo.Orientation")
            ? data.GetQuery("System.Photo.Orientation") switch { (ushort)3 => 180, (ushort)6 => 90, (ushort)8 => 270, _ => 0 }
            : 0;
        return From(turn == 0 ? frame : new TransformedBitmap(frame, new RotateTransform(turn)));
    }
}
