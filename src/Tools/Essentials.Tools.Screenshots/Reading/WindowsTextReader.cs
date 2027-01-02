using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Essentials.Tools.Screenshots;

/// <summary>Reads text with the reader that is part of Windows. It works offline, and the picture stays on the PC.</summary>
public static class WindowsTextReader
{
    /// <summary>The languages Windows can read on this PC, as a code such as "en-GB" and a name.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages() =>
        [.. OcrEngine.AvailableRecognizerLanguages.Select(l => (l.LanguageTag, l.DisplayName))];

    /// <summary>The words on each line, or null when Windows has no reader for any of the person's languages.</summary>
    public static async Task<IReadOnlyList<IReadOnlyList<string>>?> ReadAsync(byte[] pixels, int width, int height, string language)
    {
        if (Engine(language) is not { } engine) return null;
        var ready = TextPicture.Prepare(pixels, width, height, (int)OcrEngine.MaxImageDimension);
        using var picture = SoftwareBitmap.CreateCopyFromBuffer(
            ready.Pixels.AsBuffer(), BitmapPixelFormat.Bgra8, ready.Width, ready.Height, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(picture);
        return [.. result.Lines.Select(line => line.Words.Select(word => word.Text).ToArray())];
    }

    private static OcrEngine? Engine(string language)
    {
        // A chosen language can have been removed from Windows since.
        if (language.Length > 0 && Language.IsWellFormed(language) && OcrEngine.TryCreateFromLanguage(new Language(language)) is { } chosen) return chosen;
        if (OcrEngine.TryCreateFromUserProfileLanguages() is { } own) return own;
        return OcrEngine.AvailableRecognizerLanguages is [var first, ..] ? OcrEngine.TryCreateFromLanguage(first) : null;
    }
}
