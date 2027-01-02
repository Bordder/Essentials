using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Essentials.Tools.Screenshots;

/// <summary>Reads text with the reader that is part of Windows. It works offline, and the picture stays on the PC.</summary>
public static class WindowsTextReader
{
    private const int SmallArea = 500_000;

    /// <summary>The languages Windows can read on this PC, as a code such as "en-GB" and a name.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages() =>
        [.. OcrEngine.AvailableRecognizerLanguages.Select(l => (l.LanguageTag, l.DisplayName))];

    /// <summary>The lines of text, or null when Windows has no reader for any of the person's languages.</summary>
    public static async Task<IReadOnlyList<TextLine>?> ReadAsync(byte[] pixels, int width, int height, string language)
    {
        if (Engine(language) is not { } engine) return null;
        foreach (var size in TextPicture.Sizes)
        {
            var lines = await ReadAsync(engine, TextPicture.Prepare(pixels, width, height, (int)OcrEngine.MaxImageDimension, size));
            // Only a small area, such as a single word, is worth another look.
            if (lines.Count > 0 || width * (long)height > SmallArea) return lines;
        }
        return [];
    }

    private static async Task<IReadOnlyList<TextLine>> ReadAsync(OcrEngine engine, (byte[] Pixels, int Width, int Height) ready)
    {
        using var picture = SoftwareBitmap.CreateCopyFromBuffer(
            ready.Pixels.AsBuffer(), BitmapPixelFormat.Bgra8, ready.Width, ready.Height, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(picture);
        return [.. result.Lines.Where(line => line.Words.Count > 0).Select(line =>
        {
            var words = line.Words;
            double left = words.Min(w => w.BoundingRect.Left), top = words.Min(w => w.BoundingRect.Top);
            return new TextLine([.. words.Select(w => w.Text)], left, top,
                words.Max(w => w.BoundingRect.Right) - left, words.Max(w => w.BoundingRect.Bottom) - top);
        })];
    }

    private static OcrEngine? Engine(string language)
    {
        // A chosen language can have been removed from Windows since.
        if (language.Length > 0 && Language.IsWellFormed(language) && OcrEngine.TryCreateFromLanguage(new Language(language)) is { } chosen) return chosen;
        if (OcrEngine.TryCreateFromUserProfileLanguages() is { } own) return own;
        return OcrEngine.AvailableRecognizerLanguages is [var first, ..] ? OcrEngine.TryCreateFromLanguage(first) : null;
    }
}
