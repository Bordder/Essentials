using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Essentials.FileIndex;

namespace Essentials.Tools.FileSearch;

/// <summary>
/// The icons Explorer shows. Most depend only on the file type and are kept. Programs and shortcuts have their
/// own, and those are read on a separate thread because a slow drive would freeze the list.
/// </summary>
internal static class ShellIcons
{
    private const uint Icon = 0x100, UseAttributes = 0x10, Large = 0x0;
    private const int MostOwnIcons = 2000;
    private static readonly HashSet<string> OwnIcon = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".appref-ms" };
    private static readonly Dictionary<string, ImageSource?> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<(string Key, FoundItem Item, Action<ImageSource> Ready)> Waiting = new(new ConcurrentStack<(string, FoundItem, Action<ImageSource>)>());
    private static Thread? _worker;

    /// <summary>Call on the UI thread. The answer comes at once when it is known, and otherwise later on the same thread.</summary>
    public static void Get(FoundItem item, Action<ImageSource> ready)
    {
        var extension = Path.GetExtension(item.Name);
        var key = item.IsFolder ? "\\" : OwnIcon.Contains(extension) ? item.Path : extension;
        if (Known.TryGetValue(key, out var icon))
        {
            if (icon is not null) ready(icon);
            return;
        }
        if (_worker is null)
        {
            _worker = new Thread(Work) { IsBackground = true, Name = "File Search icons" };
            _worker.SetApartmentState(ApartmentState.STA); // some icon handlers insist
            _worker.Start();
        }
        Waiting.Add((key, item, ready));
    }

    private static void Work()
    {
        foreach (var (key, item, ready) in Waiting.GetConsumingEnumerable())
        {
            var icon = Load(item, key == item.Path) ?? Load(item, false);
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (Known.Count > MostOwnIcons) Known.Clear();
                Known[key] = icon;
                if (icon is not null) ready(icon);
            });
        }
    }

    private static ImageSource? Load(FoundItem item, bool fromFile)
    {
        var info = new FileInfoData();
        var attributes = item.IsFolder ? 0x10u : 0x80u;
        var path = fromFile ? item.Path : item.IsFolder ? "folder" : "file" + Path.GetExtension(item.Name);
        if (SHGetFileInfoW(path, attributes, ref info, (uint)Marshal.SizeOf<FileInfoData>(), Icon | Large | (fromFile ? 0 : UseAttributes)) == 0 || info.Icon == 0) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is COMException or ArgumentException) { return null; }
        finally { DestroyIcon(info.Icon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoData
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint SHGetFileInfoW(string path, uint attributes, ref FileInfoData info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}
