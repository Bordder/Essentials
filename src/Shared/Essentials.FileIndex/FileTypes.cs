namespace Essentials.FileIndex;

/// <summary>A group of file types that the person can filter by.</summary>
public sealed class FileType(string name, bool? folders, params string[] extensions)
{
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _extensions =
        new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

    public string Name => name;

    internal bool Matches(ReadOnlySpan<char> fileName, bool isFolder)
    {
        if (folders is { } wanted && wanted != isFolder) return false;
        if (extensions.Length == 0) return true;
        var dot = fileName.LastIndexOf('.');
        return dot >= 0 && _extensions.Contains(fileName[(dot + 1)..]);
    }
}

public static class FileTypes
{
    public static readonly FileType Everything = new("Everything", null);
    public static readonly FileType Folders = new("Folders", true);
    public static readonly FileType Documents = new("Documents", false,
        "pdf", "doc", "docx", "docm", "dot", "dotx", "odt", "rtf", "txt", "md", "xls", "xlsx", "xlsm", "ods", "csv", "tsv",
        "ppt", "pptx", "pptm", "pps", "ppsx", "odp", "epub", "mobi", "azw3", "djvu", "xps", "one", "tex", "pages", "numbers", "key");
    public static readonly FileType Pictures = new("Pictures", false,
        "jpg", "jpeg", "jfif", "png", "gif", "bmp", "webp", "tif", "tiff", "heic", "heif", "avif", "jxl", "svg", "ico", "psd",
        "ai", "eps", "xcf", "kra", "raw", "dng", "cr2", "cr3", "nef", "arw", "orf", "rw2", "raf", "tga", "dds", "exr", "hdr");
    public static readonly FileType Videos = new("Videos", false,
        "mp4", "mkv", "avi", "mov", "wmv", "webm", "flv", "m4v", "mpg", "mpeg", "m2ts", "mts", "3gp", "ogv", "vob", "divx");
    public static readonly FileType Music = new("Music", false,
        "mp3", "flac", "wav", "aac", "m4a", "ogg", "opus", "wma", "aiff", "aif", "alac", "ape", "mid", "midi", "mka", "m4b");
    public static readonly FileType Apps = new("Apps", false, "exe", "msi", "msix", "appx", "bat", "cmd", "ps1", "lnk", "url", "appref-ms", "com");
    public static readonly FileType Archives = new("Archives", false,
        "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst", "iso", "cab", "lz4", "jar", "img", "wim");

    public static IReadOnlyList<FileType> All { get; } = [Everything, Folders, Documents, Pictures, Videos, Music, Apps, Archives];
}
