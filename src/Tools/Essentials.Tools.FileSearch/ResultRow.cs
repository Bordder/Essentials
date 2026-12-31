using System.Windows.Media;
using Essentials.Core;
using Essentials.FileIndex;

namespace Essentials.Tools.FileSearch;

/// <summary>One line in the results.</summary>
public sealed class ResultRow(FoundItem item, IReadOnlyList<Highlight> highlights) : Observable
{
    private ImageSource? _icon;

    public FoundItem Item => item;
    public string Name => item.Name;
    public IReadOnlyList<Highlight> Highlights => highlights;
    public string Folder => item.Folder;
    public string Path => item.Path;
    public string SizeText { get; } = Display.Size(item.Size);
    public string ModifiedText { get; } = Display.Date(item.Modified);
    public string? FullDate => item.Modified?.ToString("f");
    public double Opacity => item.IsHidden ? 0.6 : 1;

    /// <summary>Read only when the row comes into view, so off-screen rows cost nothing.</summary>
    public ImageSource? Icon
    {
        get
        {
            if (_icon is null) ShellIcons.Get(item, icon => { _icon = icon; Raise(); });
            return _icon;
        }
    }

    // What screen readers say for the row.
    public override string ToString() => $"{item.Name}, {(item.IsFolder ? "folder" : SizeText)}, in {item.Folder}";
}
