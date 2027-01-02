using System.Buffers.Binary;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>Windows puts pictures on the clipboard as a bitmap file without its first 14 bytes.</summary>
public static class Dib
{
    /// <summary>Adds the missing bytes. Returns null when this is not a picture.</summary>
    public static byte[]? ToBitmapFile(byte[] dib)
    {
        if (dib.Length < 40) return null;
        var header = BinaryPrimitives.ReadInt32LittleEndian(dib);
        if (header < 40 || header > dib.Length) return null;
        int bits = BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(14));
        var compression = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(16));
        var colours = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(32));
        if (colours is < 0 or > 256) return null;
        if (colours == 0 && bits is > 0 and <= 8) colours = 1 << bits;
        // Only the oldest header keeps its colour masks outside itself.
        var masks = header != 40 ? 0 : compression switch { 3 => 12, 6 => 16, _ => 0 };
        var pixels = header + masks + colours * 4;
        if (pixels >= dib.Length) return null;

        var file = new byte[14 + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), 14 + pixels);
        dib.CopyTo(file, 14);
        return file;
    }
}
