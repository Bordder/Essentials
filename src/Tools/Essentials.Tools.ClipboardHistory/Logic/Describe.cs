using System.Globalization;
using System.Text;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>The words that a row shows for an entry.</summary>
public static class Describe
{
    private const int TitleLength = 160;

    private static readonly Dictionary<string, string> AppNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge"] = "Edge", ["winword"] = "Word", ["powerpnt"] = "PowerPoint", ["olk"] = "Outlook", ["Code"] = "VS Code",
        ["opera_gx"] = "Opera GX", ["WindowsTerminal"] = "Terminal", ["ms-teams"] = "Teams", ["notepad++"] = "Notepad++",
        ["SnippingTool"] = "Snipping Tool", ["explorer"] = "File Explorer", ["devenv"] = "Visual Studio", ["obs64"] = "OBS",
    };

    /// <summary>A readable name from a process name, without opening the program to ask.</summary>
    public static string App(string process) =>
        process.Length == 0 ? "" : AppNames.TryGetValue(process, out var name) ? name : char.ToUpperInvariant(process[0]) + process[1..];

    /// <summary>One line of the content. When a search word is far into a long text, the line starts near it.</summary>
    public static string Title(Entry entry, string[] words) => entry.Kind switch
    {
        EntryKind.Picture => "Picture",
        EntryKind.Files => string.Join(", ", entry.Files.Take(20).Select(FileName)),
        _ => Snippet(entry.Text, words),
    };

    private static string Snippet(string text, string[] words)
    {
        var start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
        var hit = words.Select(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        var cut = hit - start > 60;
        if (cut)
        {
            start = hit - 24;
            while (start < hit && !char.IsWhiteSpace(text[start])) start++;
            if (start == hit) start = hit - 24;
            if (char.IsLowSurrogate(text[start])) start++;
        }

        var line = new StringBuilder(cut ? "…" : "");
        var space = false;
        for (var i = start; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]) || char.IsControl(text[i])) { space = true; continue; }
            if (line.Length >= TitleLength && !char.IsLowSurrogate(text[i])) return line.Append('…').ToString();
            if (space && line.Length > 0 && line[^1] != '…') line.Append(' ');
            space = false;
            line.Append(text[i]);
        }
        return line.ToString();
    }

    public static string Detail(Entry entry, DateTime nowUtc, CultureInfo culture)
    {
        var size = entry.Kind switch
        {
            EntryKind.Picture => $"{entry.Width} × {entry.Height}",
            EntryKind.Files when entry.Files.Length > 1 => $"{entry.Files.Length} files",
            EntryKind.Text when Lines(entry.Text) is > 1 and var lines => $"{lines.ToString("N0", culture)} lines",
            _ => "",
        };
        return string.Join("  ·  ", new[] { App(entry.App), Age(entry.CopiedAt, nowUtc, culture), size }.Where(part => part.Length > 0));
    }

    private static int Lines(string text) => text.AsSpan().Trim().Count('\n') + 1;

    public static string Age(DateTime utc, DateTime nowUtc, CultureInfo culture)
    {
        var passed = nowUtc - utc;
        if (passed < TimeSpan.FromMinutes(1)) return "just now";
        if (passed < TimeSpan.FromHours(1)) return $"{(int)passed.TotalMinutes} min ago";
        var local = utc.ToLocalTime();
        var time = local.ToString("t", culture);
        return (nowUtc.ToLocalTime().Date - local.Date).Days switch
        {
            0 => time,
            1 => $"yesterday {time}",
            < 7 => $"{local.ToString("dddd", culture)} {time}",
            _ => local.ToString("d MMM yyyy", culture),
        };
    }

    // Path.GetFileName only knows backslashes on Windows, and the tests also run elsewhere.
    public static string FileName(string path)
    {
        var name = path.TrimEnd('\\', '/');
        return name[(name.LastIndexOfAny(['\\', '/']) + 1)..];
    }
}
