using System.Text;

namespace Essentials.Tools.Archives.Engine;

/// <summary>Turns names from an archive, which anyone may have crafted, into safe relative Windows paths.</summary>
public static class SafePath
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>
    /// Forward slashes, no root, no ".." and no names that Windows refuses or treats specially.
    /// The result can never point outside the folder it is joined to. Empty when nothing is left.
    /// </summary>
    public static string Clean(string path) => string.Join('/', path
        .Split('/', '\\')
        .Where(part => part.Length > 0 && part != "." && part != "..")
        .Select(CleanName));

    /// <summary>Makes one file or folder name valid.</summary>
    public static string CleanName(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (var c in name) text.Append(c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c);

        // Windows silently drops trailing dots and spaces, which would make two names the same.
        for (var i = text.Length - 1; i >= 0 && text[i] is '.' or ' '; i--) text[i] = '_';

        var stem = text.ToString().Split('.')[0].TrimEnd(' ');
        if (Reserved.Contains(stem)) text.Insert(0, '_');
        return text.ToString();
    }

    /// <summary>"name (2).ext" and so on, until <paramref name="isTaken"/> says it is free.</summary>
    public static string Unique(string path, bool isFolder, Func<string, bool> isTaken)
    {
        if (!isTaken(path)) return path;
        var slash = path.LastIndexOfAny(['/', '\\']);
        var folder = path[..(slash + 1)];
        var name = path[(slash + 1)..];
        var extension = isFolder ? "" : ExtensionOf(name);
        var stem = name[..^extension.Length];
        for (var i = 2; ; i++)
        {
            var candidate = $"{folder}{stem} ({i}){extension}";
            if (!isTaken(candidate)) return candidate;
        }
    }

    /// <summary>The extension, counting .tar.gz and similar as one.</summary>
    public static string ExtensionOf(string name)
    {
        var last = Path.GetExtension(name);
        var before = Path.GetExtension(name[..^last.Length]);
        return before.Equals(".tar", StringComparison.OrdinalIgnoreCase) ? before + last : last;
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
}
