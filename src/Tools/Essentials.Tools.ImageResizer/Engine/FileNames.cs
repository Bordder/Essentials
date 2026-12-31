using System.Text.RegularExpressions;

namespace Essentials.ImageResizer;

/// <summary>Builds the names of new files. "{name}", "{size}", "{width}" and "{height}" are filled in.</summary>
public static partial class FileNames
{
    public const string DefaultPattern = "{name} ({size})";

    // Fixed, because Path.GetInvalidFileNameChars only knows the system it runs on.
    private const string Forbidden = "<>:\"/\\|?*";

    public static string Build(string pattern, string name, string size, int width, int height)
    {
        var filled = Token().Replace(pattern, match => match.Value switch
        {
            "{name}" => name,
            "{size}" => size,
            "{width}" => width.ToString(),
            _ => height.ToString(),
        });
        return string.Concat(filled.Select(c => Forbidden.Contains(c) || char.IsControl(c) ? '-' : c)).Trim().TrimEnd('.', ' ');
    }

    /// <summary>What is wrong with the pattern, in words for the person, or null when it can be used.</summary>
    public static string? PatternProblem(string pattern)
    {
        if (!pattern.Contains("{name}")) return "The file name needs {name} in it, or every picture would get the same name.";
        return pattern.Any(c => Forbidden.Contains(c) || char.IsControl(c)) ? "A file name can't contain any of these: < > : \" / \\ | ? *" : null;
    }

    /// <summary>
    /// Moves a file to the wanted path, or to "name (2)" and so on when that is taken. The move itself
    /// decides, so two pictures that finish together can't overwrite each other.
    /// </summary>
    public static string MoveToFree(string from, string wanted)
    {
        var stem = Path.Combine(Path.GetDirectoryName(wanted)!, Path.GetFileNameWithoutExtension(wanted));
        for (var number = 1; ; number++)
        {
            var target = number == 1 ? wanted : $"{stem} ({number}){Path.GetExtension(wanted)}";
            if (Path.Exists(target)) continue;
            try
            {
                File.Move(from, target, overwrite: false);
                return target;
            }
            catch (IOException) when (Path.Exists(target))
            {
                // Somebody took the name in between. Try the next one.
            }
        }
    }

    [GeneratedRegex(@"\{(name|size|width|height)\}")]
    private static partial Regex Token();
}
