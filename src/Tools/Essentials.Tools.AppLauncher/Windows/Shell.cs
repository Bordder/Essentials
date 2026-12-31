using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.AppLauncher;

/// <summary>Asks Windows for installed apps and icons. Reads the shell's own lists and never looks at running programs.</summary>
internal static class Shell
{
    private const string AppsFolder = @"shell:AppsFolder\";
    private const uint NormalDisplay = 0;
    private const uint ParentRelativeParsing = 0x80018001;

    /// <summary>Everything in the Start menu's app list, including Store apps.</summary>
    public static IReadOnlyList<LaunchItem> InstalledApps()
    {
        var itemId = typeof(IShellItem).GUID;
        SHCreateItemFromParsingName("shell:AppsFolder", 0, itemId, out var folderObject);
        var folder = (IShellItem)folderObject;
        var enumItems = new Guid("94f60519-2850-4924-aa5a-d15e84868039");
        folder.BindToHandler(0, enumItems, typeof(IEnumShellItems).GUID, out var listObject);
        var list = (IEnumShellItems)listObject;

        var apps = new List<LaunchItem>();
        while (list.Next(1, out var item, out var got) == 0 && got == 1)
        {
            try
            {
                if (Text(item, NormalDisplay) is { Length: > 0 } name && Text(item, ParentRelativeParsing) is { Length: > 0 } id)
                    apps.Add(ToItem(name, id, LinkTarget(item)));
            }
            finally { Marshal.ReleaseComObject(item); }
        }
        Marshal.ReleaseComObject(list);
        Marshal.ReleaseComObject(folder);
        return apps;
    }

    private static LaunchItem ToItem(string name, string id, string? location)
    {
        const string steam = "steam://rungameid/";
        if (id.StartsWith(steam, StringComparison.OrdinalIgnoreCase))
            return new LaunchItem("steam:" + id[steam.Length..], name, "Steam game", ItemKind.Game, id) { IconPath = AppsFolder + id };
        if (Address.Scheme(id) is "http" or "https")
            return new LaunchItem("app:" + id, name, "Web link", ItemKind.App, id) { IconPath = AppsFolder + id };
        return new LaunchItem("app:" + id, name, "App", ItemKind.App, AppsFolder + id)
        {
            Location = location is not null && Path.IsPathRooted(location) ? location : null,
        };
    }

    private static string? Text(IShellItem item, uint form)
    {
        if (item.GetDisplayName(form, out var pointer) != 0) return null;
        try { return Marshal.PtrToStringUni(pointer); }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    private static string? LinkTarget(IShellItem item)
    {
        if (item is not IShellItem2 extended) return null;
        var key = new PropertyKey { Format = new Guid("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), Id = 2 }; // System.Link.TargetParsingPath
        if (extended.GetString(key, out var pointer) != 0) return null;
        try { return Marshal.PtrToStringUni(pointer); }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    /// <summary>The icon Explorer shows for a path or shell address, or null.</summary>
    public static ImageSource? Icon(string path, int size)
    {
        const int iconOnly = 0x4;
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingNameQuiet(path, 0, id, out var item) != 0) return null;
        try
        {
            if (((IShellItemImageFactory)item).GetImage(new Size { Width = size, Height = size }, iconOnly, out var bitmap) != 0) return null;
            try { return ToImage(bitmap); }
            finally { DeleteObject(bitmap); }
        }
        finally { Marshal.ReleaseComObject(item); }
    }

    /// <summary>Copies the pixels by hand, because WPF's own conversion ignores that the colours are premultiplied.</summary>
    private static BitmapSource? ToImage(nint bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<BitmapHead>(), out var head) == 0 || head.Width <= 0 || head.Height <= 0) return null;
        var info = new BitmapInfo { Size = 40, Width = head.Width, Height = -head.Height, Planes = 1, Bits = 32 };
        var pixels = new byte[head.Width * head.Height * 4];
        var screen = GetDC(0);
        try { if (GetDIBits(screen, bitmap, 0, (uint)head.Height, pixels, ref info, 0) == 0) return null; }
        finally { _ = ReleaseDC(0, screen); }

        // Windows sometimes hands back a blank picture instead of an error.
        if (pixels.AsSpan().IndexOfAnyExcept((byte)0) < 0) return null;
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length && !hasAlpha; i += 4) hasAlpha = pixels[i] != 0;
        var image = BitmapSource.Create(head.Width, head.Height, 96, 96, hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, head.Width * 4);
        image.Freeze();
        return image;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHead { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public nint Bits; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public ushort Planes, Bits;
        public int Compression, ImageSize, XPixels, YPixels, Used, Important;
        public int Colours; // GetDIBits may write one palette entry.
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(nint context, in Guid handler, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        void GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint form, out nint name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        // IShellItem's methods come first in the table. Only GetString is called.
        void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys(); void Update();
        void GetProperty(); void GetCLSID(); void GetFileTime(); void GetInt32();
        [PreserveSig] int GetString(in PropertyKey key, out nint text);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem item, out uint fetched);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHCreateItemFromParsingName")]
    private static extern int SHCreateItemFromParsingNameQuiet(string path, nint context, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object item);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint handle, int size, out BitmapHead head);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, ref BitmapInfo info, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
}
