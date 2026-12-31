using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.VolumeMixer.Apps;

/// <summary>Reads an app's icon, and a Store app's real name, from the files on disk.</summary>
internal static class ShellLook
{
    private const int IconSize = 64; // Drawn at 32, so it stays sharp at 200% scaling.

    public static Task<(string? Name, ImageSource? Icon)> LoadAsync(AppIdentity app)
    {
        var result = new TaskCompletionSource<(string?, ImageSource?)>();
        // Icon handlers from other programs expect this kind of thread.
        var thread = new Thread(() =>
        {
            try { result.SetResult(Load(app)); }
            catch (Exception) { result.SetResult((null, null)); } // A missing icon is not worth an error.
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static (string?, ImageSource?) Load(AppIdentity app)
    {
        if (app.PackageId is { } package && Open($@"shell:AppsFolder\{package}") is { } packaged)
        {
            packaged.GetDisplayName(0, out var name);
            if (Icon(packaged) is { } icon) return (name, icon);
        }
        return (null, app.Path is { } path && Open(path) is { } file ? Icon(file) : null);
    }

    private static IShellItem? Open(string name) =>
        SHCreateItemFromParsingName(name, 0, typeof(IShellItem).GUID, out var item) >= 0 ? item : null;

    private static BitmapSource? Icon(IShellItem item)
    {
        const int iconOnly = 4;
        if (((IShellItemImageFactory)item).GetImage(new Size(IconSize, IconSize), iconOnly, out var bitmap) < 0) return null;
        try
        {
            // Copied by hand, because WPF's own conversion loses the transparent edges.
            var header = new BitmapHeader { Size = 40, Width = IconSize, Height = -IconSize, Planes = 1, Bits = 32 };
            var pixels = new byte[IconSize * IconSize * 4];
            var screen = GetDC(0);
            var rows = GetDIBits(screen, bitmap, 0, IconSize, pixels, ref header, 0);
            _ = ReleaseDC(0, screen);
            // Very old icons carry no transparency, which would make them invisible. An all-black one is no icon at all.
            if (rows == 0 || pixels.All(value => value == 0)) return null;
            var format = pixels.Where((_, i) => i % 4 == 3).Any(alpha => alpha != 0) ? PixelFormats.Pbgra32 : PixelFormats.Bgr32;
            var image = BitmapSource.Create(IconSize, IconSize, 96, 96, format, null, pixels, IconSize * 4);
            image.Freeze();
            return image;
        }
        finally { DeleteObject(bitmap); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Size(int width, int height)
    {
        public readonly int Width = width, Height = height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, XPerMetre, YPerMetre, Used, Important;
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        void GetDisplayName(int form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string name, nint context, in Guid interfaceId, out IShellItem item);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint context);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint context, nint bitmap, int start, int lines, byte[] pixels, ref BitmapHeader header, int usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
}
