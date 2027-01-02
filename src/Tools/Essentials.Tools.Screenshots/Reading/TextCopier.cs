using System.Runtime.InteropServices;
using System.Windows;

namespace Essentials.Tools.Screenshots;

/// <summary>Puts the text in a picture on the clipboard.</summary>
public sealed class TextCopier(ScreenshotsSettings settings, Action<string, Exception?> log)
{
    /// <summary>Returns a message for the person, whether it worked or not.</summary>
    public async Task<string> CopyAsync(Shot shot)
    {
        string language = settings.TextLanguage, text;
        try
        {
            var lines = await Task.Run(() => WindowsTextReader.ReadAsync(shot.Pixels, shot.Width, shot.Height, language));
            if (lines is null) return "Windows has no text reader for your language yet. The Screenshots page shows how to add one.";
            text = ReadText.Join(TextRows.Arrange(lines), settings.TextAsParagraph, Environment.NewLine);
        }
        catch (Exception error)
        {
            log("Could not read text", error);
            return $"Windows could not read the text: {error.Message}";
        }
        // What was on the clipboard stays when there is nothing to replace it with.
        if (text.Length == 0) return "No text found there.";

        try { Clipboard.SetDataObject(text, copy: true); }
        catch (ExternalException error)
        {
            log("Could not copy text", error);
            return "Another app is using the clipboard. Try again.";
        }
        return $"Text copied:\n{ReadText.Preview(text)}";
    }
}
