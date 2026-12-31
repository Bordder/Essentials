using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.Archives;

/// <summary>The icons Explorer uses, looked up by file ending only, so nothing in the archive is read.</summary>
internal static class FileIcons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? For(string name, bool isFolder)
    {
        var key = isFolder ? "/" : System.IO.Path.GetExtension(name);
        if (Cache.TryGetValue(key, out var icon)) return icon;
        return Cache[key] = Load(isFolder ? "folder" : "file" + key, isFolder ? 0x10u : 0x80u);
    }

    private static ImageSource? Load(string name, uint attributes)
    {
        const uint iconSmallByAttributes = 0x100 | 0x1 | 0x10;
        var info = new ShellFileInfo();
        if (SHGetFileInfo(name, attributes, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), iconSmallByAttributes) == 0 || info.Icon == 0) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (COMException) { return null; }
        finally { DestroyIcon(info.Icon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public nint Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref ShellFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}
