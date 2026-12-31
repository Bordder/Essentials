using System.Windows.Media;
using Essentials.Tools.Archives.Engine;

namespace Essentials.Tools.Archives;

/// <summary>A file or folder in the list. Folders exist here even when the archive only implies them.</summary>
public sealed class ArchiveRow(string path, ArchiveEntry? entry, bool isFolder)
{
    public string Path => path;
    public ArchiveEntry? Entry => entry;
    public bool IsFolder => isFolder;
    public string Name { get; } = path[(path.LastIndexOf('/') + 1)..];
    public string Folder { get; } = path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
    public long Size { get; set; } = entry?.Size ?? 0;
    public DateTime? Modified => entry?.Modified?.ToLocalTime();
    public bool IsLocked => entry?.IsEncrypted == true;

    public string Type { get; } = isFolder ? "Folder" : System.IO.Path.GetExtension(path) is { Length: > 1 } e ? e[1..].ToUpperInvariant() : "File";
    public string SizeText => entry is { IsFolder: false, Size: null } ? "" : Sizes.Format(Size);
    public string ModifiedText => Modified?.ToString("g") ?? "";
    public string Note => entry?.LinkTo is not null ? "Link, not extracted" : IsLocked ? "Password" : "";
    public ImageSource? Icon => FileIcons.For(Name, isFolder);

    /// <summary>Groups every row by the folder it sits in, and adds up folder sizes.</summary>
    public static Dictionary<string, List<ArchiveRow>> BuildTree(IEnumerable<ArchiveEntry> entries)
    {
        var tree = new Dictionary<string, List<ArchiveRow>>(StringComparer.OrdinalIgnoreCase) { [""] = [] };
        var folders = new Dictionary<string, ArchiveRow>(StringComparer.OrdinalIgnoreCase);
        var list = entries.ToList();
        foreach (var entry in list.Where(e => e.IsFolder).OrderBy(e => e.Path.Length)) AddFolder(entry.Path, entry);
        foreach (var entry in list.Where(e => !e.IsFolder))
        {
            var row = new ArchiveRow(entry.Path, entry, false);
            if (row.Folder.Length > 0) AddFolder(row.Folder, null);
            tree[row.Folder].Add(row);
            for (var folder = row.Folder; folder.Length > 0; folder = folders[folder].Folder) folders[folder].Size += row.Size;
        }
        return tree;

        void AddFolder(string path, ArchiveEntry? entry)
        {
            if (folders.ContainsKey(path)) return;
            var row = new ArchiveRow(path, entry, true);
            if (row.Folder.Length > 0) AddFolder(row.Folder, null);
            folders[path] = row;
            tree[path] = [];
            tree[row.Folder].Add(row);
        }
    }
}
