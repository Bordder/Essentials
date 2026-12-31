namespace Essentials.ImageResizer;

public enum PictureKind { Jpeg, Png, Gif, Bmp, Tiff, WebP, Heic, Avif }

/// <summary>Which files count as pictures.</summary>
public static class PictureFiles
{
    public static IReadOnlyList<string> Extensions { get; } =
        [".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".tif", ".tiff", ".webp", ".heic", ".heif", ".hif", ".avif"];

    public static bool HasPictureExtension(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The kind by the file's first bytes. The name is not trusted, because it can be wrong or misleading.</summary>
    public static PictureKind? Detect(ReadOnlySpan<byte> start)
    {
        if (start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return PictureKind.Jpeg;
        if (start.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return PictureKind.Png;
        if (start.StartsWith("GIF87a"u8) || start.StartsWith("GIF89a"u8)) return PictureKind.Gif;
        if (start.StartsWith("BM"u8)) return PictureKind.Bmp;
        if (start.StartsWith("II*\0"u8) || start.StartsWith("MM\0*"u8)) return PictureKind.Tiff;
        if (start.Length < 12) return null;
        if (start.StartsWith("RIFF"u8) && start[8..].StartsWith("WEBP"u8)) return PictureKind.WebP;
        if (!start[4..].StartsWith("ftyp"u8)) return null;

        var brand = start[8..12];
        if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8)) return PictureKind.Avif;
        ReadOnlySpan<byte> heic = "heicheixhevchevxheimheismif1msf1"u8;
        for (var i = 0; i < heic.Length; i += 4)
            if (!brand.SequenceEqual(heic.Slice(i, 4))) continue;
            // mif1 says only "a HEIF picture", so AVIF files can carry it too and name themselves later in the list.
            else return i >= 24 && start[12..].IndexOf("avif"u8) >= 0 ? PictureKind.Avif : PictureKind.Heic;
        return null;
    }

    /// <summary>True for ".jpeg" on a JPEG and so on, so the file's own ending can stay.</summary>
    public static bool ExtensionFits(string extension, PictureKind kind) => extension.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => kind == PictureKind.Jpeg,
        ".bmp" or ".dib" => kind == PictureKind.Bmp,
        ".tif" or ".tiff" => kind == PictureKind.Tiff,
        _ => extension.Equals(Extension(kind), StringComparison.OrdinalIgnoreCase),
    };

    public static string Extension(PictureKind kind) => kind switch
    {
        PictureKind.Jpeg => ".jpg",
        PictureKind.Tiff => ".tif",
        _ => "." + kind.ToString().ToLowerInvariant(),
    };

    /// <summary>The pictures among the paths, plus those directly inside any folder. Each comes once, in order.</summary>
    public static IReadOnlyList<string> Expand(IEnumerable<string> paths)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        return [.. paths
            .SelectMany<string, string>(path => Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", options).Order(StringComparer.CurrentCultureIgnoreCase)
                : [path])
            .Where(HasPictureExtension)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
