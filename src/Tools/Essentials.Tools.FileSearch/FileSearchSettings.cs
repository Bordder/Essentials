namespace Essentials.Tools.FileSearch;

public sealed class FileSearchSettings
{
    /// <summary>False until the person chose how to scan. No drive is read before that.</summary>
    public bool IsSetUp { get; set; }

    /// <summary>Drives to search, such as "C:\".</summary>
    public List<string> Drives { get; set; } = [];

    public List<string> ExcludedFolders { get; set; } = [];

    public bool ShowHidden { get; set; } = true;

    /// <summary>Opens the search window from anywhere. Empty means no shortcut.</summary>
    public string Shortcut { get; set; } = "Ctrl+Alt+F";
}
