using System.Net;
using System.Text.RegularExpressions;

namespace Essentials.Tools.AppLauncher;

/// <summary>Tells web addresses and file paths apart from ordinary words.</summary>
public static partial class Address
{
    // Things people type that look like a web address but are file or product names.
    private static readonly HashSet<string> NotDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "msi", "bat", "cmd", "ps1", "dll", "lnk", "url", "txt", "log", "ini", "cfg", "json", "xml", "csv", "pdf",
        "doc", "docx", "xls", "xlsx", "ppt", "pptx", "png", "jpg", "jpeg", "gif", "webp", "svg", "mp3", "wav", "mp4", "mkv",
        "avi", "zip", "rar", "iso", "js", "ts", "css", "html", "py", "cs", "cpp", "msc", "cpl",
    };

    public static string? Web(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(text, UriKind.Absolute, out var full) && full.Host.Length > 0 ? text : null;

        if (HostPattern().Match(text) is not { Success: true } match) return null;
        var host = match.Groups["host"].Value;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return "http://" + text;
        if (Ipv4Pattern().IsMatch(host)) return host.Count(c => c == '.') == 3 && IPAddress.TryParse(host, out _) ? "http://" + text : null;

        var ending = host[(host.LastIndexOf('.') + 1)..];
        return host.Contains('.') && ending.Length > 1 && ending.All(char.IsLetter) && !NotDomains.Contains(ending)
            ? "https://" + text : null;
    }

    /// <summary>Does not check that the file exists: a sleeping network drive would freeze typing.</summary>
    public static string? FilePath(string text, Func<string, string> expandVariables)
    {
        text = text.Trim().Trim('"');
        if (text.Contains('%')) text = expandVariables(text);
        if (DrivePattern().IsMatch(text)) return text.Length == 2 ? text + "\\" : text;
        return text.StartsWith(@"\\", StringComparison.Ordinal) && text.Length > 3 ? text : null;
    }

    public static string? Search(SearchEngine engine, string query)
    {
        var start = engine switch
        {
            SearchEngine.Google => "https://www.google.com/search?q=",
            SearchEngine.Bing => "https://www.bing.com/search?q=",
            SearchEngine.DuckDuckGo => "https://duckduckgo.com/?q=",
            _ => null,
        };
        return start is null ? null : start + Uri.EscapeDataString(query.Trim());
    }

    /// <summary>"steam" for steam://run/1, and null for a path such as C:\a.exe.</summary>
    public static string? Scheme(string target)
    {
        var colon = target.IndexOf(':');
        return colon > 1 && target.AsSpan(0, colon).IndexOfAny('\\', '/', ' ') < 0 ? target[..colon].ToLowerInvariant() : null;
    }

    [GeneratedRegex(@"^(?<host>[\p{L}\d]([\p{L}\d\-.]*[\p{L}\d])?)(:\d{1,5})?([/?#].*)?$")]
    private static partial Regex HostPattern();

    [GeneratedRegex(@"^[\d.]+$")]
    private static partial Regex Ipv4Pattern();

    [GeneratedRegex(@"^[A-Za-z]:($|[\\/])")]
    private static partial Regex DrivePattern();
}
