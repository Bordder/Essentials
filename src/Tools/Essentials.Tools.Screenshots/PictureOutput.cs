using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.Screenshots;

/// <summary>Puts finished pictures on the clipboard and on disk.</summary>
public sealed class PictureOutput(ScreenshotsSettings settings, Action<string, Exception?> log)
{
    private const int JpegQuality = 92;

    /// <summary>A picture was saved to disk.</summary>
    public event Action<string>? Saved;

    public string NextPath() =>
        FileNames.Next(settings.FolderOrDefault, DateTime.Now, settings.Format == PictureFormat.Jpeg ? ".jpg" : ".png", File.Exists);

    /// <summary>Returns a sentence for the person when it fails, or null.</summary>
    public string? Copy(BitmapSource picture)
    {
        try
        {
            var data = new DataObject();
            data.SetImage(picture);
            // Browsers and chat apps prefer PNG, which also keeps transparency.
            using var png = new MemoryStream();
            Encode(picture, ".png", png);
            png.Position = 0;
            data.SetData("PNG", png);
            Clipboard.SetDataObject(data, copy: true);
            return null;
        }
        catch (ExternalException error)
        {
            log("Could not copy", error);
            return "Another app is using the clipboard. Try again.";
        }
    }

    public async Task<string> SaveAsync(BitmapSource picture, string? path)
    {
        var saved = await Task.Run(() => Write(picture, path));
        Saved?.Invoke(saved);
        return saved;
    }

    public string Save(BitmapSource picture, string? path)
    {
        var saved = Write(picture, path);
        Saved?.Invoke(saved);
        return saved;
    }

    private string Write(BitmapSource picture, string? path)
    {
        // Encoding first means a failure cannot leave half a picture in place of an old one.
        using var bytes = new MemoryStream();
        Encode(picture, path is null ? (settings.Format == PictureFormat.Jpeg ? ".jpg" : ".png") : Path.GetExtension(path), bytes);
        path ??= NextPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        bytes.WriteTo(file);
        return path;
    }

    private static void Encode(BitmapSource picture, string extension, Stream target)
    {
        BitmapEncoder encoder;
        if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            encoder = new JpegBitmapEncoder { QualityLevel = JpegQuality };
            picture = OnWhite(picture);
        }
        else encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        encoder.Save(target);
    }

    /// <summary>JPEG has no transparency, and see-through parts would turn black.</summary>
    private static BitmapSource OnWhite(BitmapSource picture)
    {
        if (picture.Format == PixelFormats.Bgr24) return picture;
        var shot = Shot.From(picture);
        for (var i = 0; i < shot.Pixels.Length; i += Mosaic.BytesPerPixel)
        {
            var white = 255 - shot.Pixels[i + 3];
            for (var channel = 0; channel < 3; channel++) shot.Pixels[i + channel] = (byte)Math.Min(255, shot.Pixels[i + channel] + white);
        }
        return new Shot(shot.Pixels, shot.Width, shot.Height, opaque: true).Bitmap;
    }

    public static void ShowInFolder(string path)
    {
        if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
        else if (Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder))
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }
}
