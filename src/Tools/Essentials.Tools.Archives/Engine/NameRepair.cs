using System.Runtime.InteropServices;
using System.Text;

namespace Essentials.Tools.Archives.Engine;

/// <summary>
/// Since 26.07, 7-Zip prefers the Linux names in a disc image, but on Windows it reads them in the old DOS character
/// set although they are UTF-8. "ü" then shows as "├╝". This turns such names back.
/// </summary>
internal static unsafe partial class NameRepair
{
    private const uint DosCodePage = 1;
    private static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);

    /// <summary>Changes a name only when its DOS bytes are valid UTF-8, which real DOS names almost never are.</summary>
    public static string? FromUtf8(string? name)
    {
        if (string.IsNullOrEmpty(name) || Ascii.IsValid(name)) return name;
        var bytes = new byte[name.Length * 4];
        int length, lossy = 0;
        fixed (char* text = name) fixed (byte* target = bytes)
            length = WideCharToMultiByte(DosCodePage, 0x400, text, name.Length, target, bytes.Length, null, &lossy);
        if (length == 0 || lossy != 0) return name; // also when the DOS set is UTF-8 already, where this call is refused
        try { return Strict.GetString(bytes, 0, length); }
        catch (DecoderFallbackException) { return name; }
    }

    [LibraryImport("kernel32.dll")]
    private static partial int WideCharToMultiByte(uint codePage, uint flags, char* text, int length, byte* target, int size, byte* fallback, int* usedFallback);
}
