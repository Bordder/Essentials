namespace Essentials.FileIndex;

/// <summary>Folders that the person does not want searched.</summary>
public sealed class Exclusions(IEnumerable<string> folders)
{
    public static readonly Exclusions None = new([]);

    private readonly string[] _folders = [.. folders.Select(f => f.Trim().TrimEnd('\\', '/')).Where(f => f.Length > 0)];

    public IReadOnlyList<string> Folders => _folders;

    /// <summary>True for an excluded folder and for everything in it.</summary>
    public bool Contains(ReadOnlySpan<char> path)
    {
        foreach (var folder in _folders)
            if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) &&
                (path.Length == folder.Length || path[folder.Length] == Path.DirectorySeparatorChar)) return true;
        return false;
    }
}
