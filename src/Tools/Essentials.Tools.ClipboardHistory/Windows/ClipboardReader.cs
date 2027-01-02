using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.ClipboardHistory;

internal enum ReadResult
{
    /// <summary>Another app has the clipboard open. Try again shortly.</summary>
    Busy,
    Copied,
    /// <summary>The clipboard was emptied.</summary>
    Wiped,
    /// <summary>Marked private, or from an app that is never saved. The content was not read.</summary>
    Private,
    TooBig,
    /// <summary>A kind of content that the history doesn't keep.</summary>
    Other,
}

internal sealed record ClipboardContent(Entry Entry, byte[]? Picture, bool FromEssentials);

/// <summary>Reads the clipboard with plain Windows calls, so the private notes are checked before any content is touched.</summary>
internal sealed class ClipboardReader
{
    private const uint UnicodeText = 13, FileList = 15, Bitmap = 8; // the last is CF_DIB, which Windows also makes from other bitmaps
    private const int MaxFormatted = 1_000_000, MaxBitmap = 160_000_000, MaxPng = 40_000_000;

    private readonly uint _excluded = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private readonly uint _canInclude = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private readonly uint _viewerIgnore = RegisterClipboardFormat("Clipboard Viewer Ignore");
    private readonly uint _html = RegisterClipboardFormat("HTML Format");
    private readonly uint _rtf = RegisterClipboardFormat("Rich Text Format");
    private readonly uint _png = RegisterClipboardFormat("PNG");

    public (ReadResult Result, ClipboardContent? Content) Read(nint window, IReadOnlyList<string> ignoredApps, bool pictures)
    {
        string app;
        bool own;
        byte[]? png = null, bitmap = null;
        if (!OpenClipboard(window)) return (ReadResult.Busy, null);
        try
        {
            (app, own) = Source();
            var notes = new CopyNotes(Has(_excluded), Has(_canInclude) ? Number(_canInclude) : null, Has(_viewerIgnore));
            if (!CopyRules.MayKeep(notes, app, ignoredApps)) return (ReadResult.Private, null);
            if (CountClipboardFormats() == 0) return (ReadResult.Wiped, null);

            var hasPicture = Has(_png) || Has(Bitmap);
            if (Has(FileList) && Files() is { Length: > 0 } files && !(hasPicture && files.Length == 1))
                return (ReadResult.Copied, new ClipboardContent(Entry.FromFiles(files, app, DateTime.UtcNow), null, own));

            if (Has(UnicodeText))
            {
                if (Size(UnicodeText) > (History.MaxTextLength + 1) * 2L) return (ReadResult.TooBig, null);
                var text = Text();
                if (!string.IsNullOrWhiteSpace(text))
                    return (ReadResult.Copied, new ClipboardContent(
                        Entry.FromText(text, Bytes(_html, MaxFormatted), Bytes(_rtf, MaxFormatted), app, DateTime.UtcNow), null, own));
                // Browser add-ons can't empty the clipboard, so they write nothing, a zero or a space instead.
                if (!hasPicture) return (text is { Length: <= 1 } ? ReadResult.Wiped : ReadResult.Other, null);
            }

            if (!hasPicture || !pictures) return (ReadResult.Other, null);
            png = Bytes(_png, MaxPng);
            if (png is null) bitmap = Bytes(Bitmap, MaxBitmap);
            if (png is null && bitmap is null) return (ReadResult.TooBig, null);
        }
        finally { CloseClipboard(); }

        // Turning a picture into PNG takes a moment. Other apps can use the clipboard meanwhile.
        return Picture(png, bitmap) is not var (bytes, width, height) ? (ReadResult.Other, null)
            : bytes.Length > MaxPng ? (ReadResult.TooBig, null)
            : (ReadResult.Copied, new ClipboardContent(Entry.FromPicture(bytes, width, height, app, DateTime.UtcNow), bytes, own));
    }

    private static (byte[] Png, int Width, int Height)? Picture(byte[]? png, byte[]? dib)
    {
        if (png is not null)
        {
            var frame = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            return (png, frame.PixelWidth, frame.PixelHeight);
        }
        if (Dib.ToBitmapFile(dib!) is not { } file) return null;
        var picture = BitmapFrame.Create(new MemoryStream(file), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(picture);
        using var output = new MemoryStream();
        encoder.Save(output);
        return (output.ToArray(), picture.PixelWidth, picture.PixelHeight);
    }

    private static (string App, bool Own) Source()
    {
        var window = GetClipboardOwner();
        if (window == 0) window = AppLauncher.Screens.GetForegroundWindow();
        if (window == 0) return ("", false);
        _ = GetWindowThreadProcessId(window, out var id);
        return id == Environment.ProcessId ? ("Essentials", true) : (ProcessNames.Of(id), false);
    }

    private static bool Has(uint format) => IsClipboardFormatAvailable(format);

    private static int? Number(uint format) => Bytes(format, 64) is { Length: >= 4 } bytes ? BitConverter.ToInt32(bytes) : null;

    private static long Size(uint format)
    {
        var handle = GetClipboardData(format);
        return handle == 0 ? 0 : (long)GlobalSize(handle);
    }

    private static string? Text()
    {
        if (Bytes(UnicodeText, int.MaxValue) is not { } bytes) return null;
        var text = Encoding.Unicode.GetString(bytes, 0, bytes.Length & ~1);
        var end = text.IndexOf('\0');
        return end < 0 ? text : text[..end];
    }

    /// <summary>A copy of the data, or null when it is missing or larger than the limit.</summary>
    private static byte[]? Bytes(uint format, int limit)
    {
        if (!Has(format)) return null;
        var handle = GetClipboardData(format);
        if (handle == 0) return null;
        var size = (long)GlobalSize(handle);
        if (size == 0 || size > limit) return null;
        var data = GlobalLock(handle);
        if (data == 0) return null;
        try
        {
            var bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { GlobalUnlock(handle); }
    }

    private static string[] Files()
    {
        var drop = GetClipboardData(FileList);
        if (drop == 0) return [];
        var files = new string[Math.Min(DragQueryFile(drop, uint.MaxValue, null, 0), 5000)];
        for (uint i = 0; i < files.Length; i++)
        {
            var name = new char[DragQueryFile(drop, i, null, 0) + 1];
            files[i] = new string(name, 0, (int)DragQueryFile(drop, i, name, (uint)name.Length));
        }
        return files;
    }

    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern int CountClipboardFormats();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("shell32.dll", EntryPoint = "DragQueryFileW", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(nint drop, uint index, [Out] char[]? name, uint length);
}
