namespace Essentials.Tools.Archives.Engine;

/// <summary>
/// Windows marks downloaded files so it can warn before they run. Extracted files must inherit the mark,
/// or an archive becomes a way around the warning.
/// </summary>
public static class DownloadMark
{
    private const string Stream = ":Zone.Identifier";

    public static byte[]? Read(string path)
    {
        try { return File.ReadAllBytes(path + Stream); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return null; }
    }

    /// <summary>Drives such as FAT32 USB sticks can't hold the mark. Extraction still goes ahead there.</summary>
    public static void Write(string path, byte[] mark)
    {
        try { File.WriteAllBytes(path + Stream, mark); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
    }
}
