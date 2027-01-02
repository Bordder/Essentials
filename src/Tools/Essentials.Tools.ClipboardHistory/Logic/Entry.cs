using System.Security.Cryptography;
using System.Text;

namespace Essentials.Tools.ClipboardHistory;

public enum EntryKind { Text, Link, Picture, Files }

/// <summary>One thing that was copied. It never changes, so a background save can read it safely.</summary>
public sealed record Entry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public EntryKind Kind { get; init; }
    public string Text { get; init; } = "";

    /// <summary>The formatted versions, exactly as the other app put them on the clipboard.</summary>
    public byte[]? Html { get; init; }
    public byte[]? Rtf { get; init; }

    public string[] Files { get; init; } = [];

    /// <summary>For pictures. The picture itself is in a file of its own, named after the id.</summary>
    public int Width { get; init; }
    public int Height { get; init; }
    public long PictureBytes { get; init; }

    /// <summary>The same content always has the same key.</summary>
    public string Key { get; init; } = "";

    /// <summary>The process name of the app it was copied from, or empty.</summary>
    public string App { get; init; } = "";
    public DateTime CopiedAt { get; init; }
    public bool Pinned { get; init; }

    public static Entry FromText(string text, byte[]? html, byte[]? rtf, string app, DateTime now) => new()
    {
        Kind = IsLink(text) ? EntryKind.Link : EntryKind.Text,
        Text = text, Html = html, Rtf = rtf, App = app, CopiedAt = now,
        Key = KeyOf("text", Encoding.Unicode.GetBytes(text)),
    };

    public static Entry FromFiles(string[] files, string app, DateTime now) => new()
    {
        Kind = EntryKind.Files, Files = files, App = app, CopiedAt = now,
        Key = KeyOf("files", Encoding.Unicode.GetBytes(string.Join('\n', files))),
    };

    public static Entry FromPicture(byte[] png, int width, int height, string app, DateTime now) => new()
    {
        Kind = EntryKind.Picture, Width = width, Height = height, PictureBytes = png.Length, App = app, CopiedAt = now,
        Key = KeyOf("picture", png),
    };

    public static bool IsLink(string text)
    {
        text = text.Trim();
        return text.Length < 4000 && !text.Any(char.IsWhiteSpace)
            && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
    }

    private static string KeyOf(string kind, byte[] content) => kind + Convert.ToHexString(SHA256.HashData(content));
}
