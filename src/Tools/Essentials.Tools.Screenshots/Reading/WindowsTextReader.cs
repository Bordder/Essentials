using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Essentials.Tools.Screenshots;

/// <summary>Reads text with the reader that is part of Windows. It works offline, and the picture stays on the PC.</summary>
public static class WindowsTextReader
{
    private const int SmallArea = 1_000_000;

    /// <summary>The languages Windows can read on this PC, as a code such as "en-GB" and a name.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages() =>
        [.. OcrEngine.AvailableRecognizerLanguages.Select(l => (l.LanguageTag, l.DisplayName))];

    /// <summary>The lines of text, or null when Windows has no reader for any of the person's languages.</summary>
    public static async Task<IReadOnlyList<TextLine>?> ReadAsync(byte[] pixels, int width, int height, string language)
    {
        if (Engine(language) is not { } engine) return null;
        IReadOnlyList<TextLine> lines = [];
        for (var look = 0; look < TextPicture.Sizes.Count; look++)
        {
            // The reader skips short words now and then. A second look finds most of them, and a third only helps when
            // there is nothing at all. A large area would take too long.
            if (look > 0 && width * (long)height > SmallArea || look > 1 && lines.Count > 0) break;
            lines = TextRows.AddSkipped(lines, await ReadAsync(engine,
                TextPicture.Prepare(pixels, width, height, (int)OcrEngine.MaxImageDimension, TextPicture.Sizes[look])));
        }
        return lines;
    }

    private static async Task<IReadOnlyList<TextLine>> ReadAsync(OcrEngine engine, (byte[] Pixels, int Width, int Height, double Scale) ready)
    {
        using var picture = SoftwareBitmap.CreateCopyFromBuffer(
            ready.Pixels.AsBuffer(), BitmapPixelFormat.Bgra8, ready.Width, ready.Height, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(picture);
        return [.. result.Lines.Where(line => line.Words.Count > 0).Select(line =>
        {
            var words = line.Words;
            double left = words.Min(w => w.BoundingRect.Left), top = words.Min(w => w.BoundingRect.Top);
            double right = words.Max(w => w.BoundingRect.Right), bottom = words.Max(w => w.BoundingRect.Bottom);
            return new TextLine([.. words.Select(w => w.Text)], (left - TextPicture.Margin) / ready.Scale, (top - TextPicture.Margin) / ready.Scale,
                (right - left) / ready.Scale, (bottom - top) / ready.Scale);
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
