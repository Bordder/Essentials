using System.IO;

namespace Essentials.Tools.Screenshots;

public static class FileNames
{
    public const string Prefix = "Screenshot ";

    /// <summary>A name that sorts by time and is not taken yet.</summary>
    public static string Next(string folder, DateTime time, string extension, Func<string, bool> exists)
    {
        var name = $"{Prefix}{time:yyyy-MM-dd HHmmss}";
        var path = Path.Combine(folder, name + extension);
        for (var n = 2; exists(path); n++) path = Path.Combine(folder, $"{name} ({n}){extension}");
        return path;
    }
}
