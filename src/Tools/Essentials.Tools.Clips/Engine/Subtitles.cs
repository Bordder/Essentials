using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Essentials.Tools.Clips.Engine;

public sealed record SubtitleCue(double Start, double End, string Text);

public static partial class Subtitles
{
    /// <summary>FFmpeg turns every text subtitle into this: eight fields, then the text with {styling}.</summary>
    public static string FromAss(string line)
    {
        var parts = line.Split(',', 9);
        var text = parts.Length == 9 ? parts[8] : line;
        return Styling().Replace(text, "").Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " ").Trim();
    }

    /// <summary>Finds "film.srt" or "film.en.srt" beside "film.mkv".</summary>
    public static string? FindBeside(string video)
    {
        var folder = Path.GetDirectoryName(video);
        var name = Path.GetFileNameWithoutExtension(video);
        if (folder is null) return null;
        try
        {
            return Directory.EnumerateFiles(folder, "*.srt")
                .Where(file => Path.GetFileNameWithoutExtension(file) is var other &&
                    (other.Equals(name, StringComparison.OrdinalIgnoreCase) || other.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(file => file.Length).FirstOrDefault();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public static List<SubtitleCue> ParseSrt(string content)
    {
        var cues = new List<SubtitleCue>();
        foreach (var block in BlankLine().Split(content.Replace("\r\n", "\n").Trim('\uFEFF', '\n', ' ')))
        {
            var lines = block.Split('\n');
            var at = Array.FindIndex(lines, line => line.Contains("-->"));
            if (at < 0) continue;
            var times = lines[at].Split("-->");
            if (ParseTime(times[0]) is not { } start || ParseTime(times[1]) is not { } end) continue;
            var text = WebUtility.HtmlDecode(Tags().Replace(string.Join('\n', lines[(at + 1)..]), "")).Trim();
            text = Styling().Replace(text, "");
            if (text.Length > 0) cues.Add(new SubtitleCue(start, end, text));
        }
        return cues;
    }

    private static double? ParseTime(string text)
    {
        var first = text.Trim().Split(' ')[0].Replace(',', '.');
        return TimeSpan.TryParse(first, CultureInfo.InvariantCulture, out var time) ? time.TotalSeconds : null;
    }

    [GeneratedRegex(@"\{[^}]*\}")] private static partial Regex Styling();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"\n\s*\n")] private static partial Regex BlankLine();
}
