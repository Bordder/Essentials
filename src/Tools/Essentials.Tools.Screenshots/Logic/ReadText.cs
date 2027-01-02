using System.Text;

namespace Essentials.Tools.Screenshots;

/// <summary>Puts the words the text reader found back together.</summary>
public static class ReadText
{
    private const int PreviewLength = 90;

    public static string Join(IEnumerable<IReadOnlyList<TextLine>> rows, bool oneParagraph, string newLine)
    {
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            var line = new StringBuilder();
            foreach (var cell in row)
            {
                // Spreadsheets put what follows a tab in the next column.
                if (line.Length > 0 && !oneParagraph) line.Append('\t');
                foreach (var word in cell.Words) Add(line, word);
            }
            if (line.Length == 0) continue;
            if (text.Length == 0) text.Append(line);
            else if (!oneParagraph) text.Append(newLine).Append(line);
            // A word split over two lines. The hyphen stays, because it may belong there, as in "well-known".
            else if (text[^1] == '-' && text.Length > 1 && char.IsLetter(text[^2])) text.Append(line);
            else Add(text, line.ToString());
        }
        return text.ToString();
    }

    /// <summary>The start of the text on one line, for the message that says it was copied.</summary>
    public static string Preview(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= PreviewLength) return line;
        var end = char.IsHighSurrogate(line[PreviewLength - 1]) ? PreviewLength - 1 : PreviewLength;
        return line[..end].TrimEnd() + "...";
    }

    private static void Add(StringBuilder text, string word)
    {
        if (word.Length == 0) return;
        // The reader returns Chinese and Japanese one character at a time, and those are written without spaces.
        if (text.Length > 0 && text[^1] != '\t' && !(HasNoSpaces(text[^1]) && HasNoSpaces(word[0]))) text.Append(' ');
        text.Append(word);
    }

    private static bool HasNoSpaces(char c) => c is
        >= '\u3000' and <= '\u30FF' or // punctuation, hiragana, katakana
        >= '\u3400' and <= '\u9FFF' or // Chinese characters
        >= '\uF900' and <= '\uFAFF' or
        >= '\uFF00' and <= '\uFFEF';   // full-width forms
}
