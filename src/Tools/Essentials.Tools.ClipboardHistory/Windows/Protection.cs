using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>Windows' own encryption, tied to the person's Windows account. Other accounts can't read the result.</summary>
internal static class Protection
{
    private const int NoQuestions = 1;

    public static byte[] Encrypt(byte[] bytes) => Run(bytes, (ref Blob from, out Blob to) => CryptProtectData(ref from, null, 0, 0, 0, NoQuestions, out to));

    public static byte[] Decrypt(byte[] bytes) => Run(bytes, (ref Blob from, out Blob to) => CryptUnprotectData(ref from, 0, 0, 0, 0, NoQuestions, out to));

    private delegate bool Call(ref Blob from, out Blob to);

    private static byte[] Run(byte[] bytes, Call call)
    {
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var from = new Blob { Length = bytes.Length, Data = pin.AddrOfPinnedObject() };
            if (!call(ref from, out var to)) throw new CryptographicException(Marshal.GetLastPInvokeError());
            try
            {
                var result = new byte[to.Length];
                Marshal.Copy(to.Data, result, 0, to.Length);
                return result;
            }
            finally { LocalFree(to.Data); }
        }
        finally { pin.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Length; public nint Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob from, string? description, nint entropy, nint reserved, nint prompt, int flags, out Blob to);
    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob from, nint description, nint entropy, nint reserved, nint prompt, int flags, out Blob to);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
