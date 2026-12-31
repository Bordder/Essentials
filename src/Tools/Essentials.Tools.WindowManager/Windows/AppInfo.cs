using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.WindowManager.Windows;

/// <summary>A program's name and icon, read from its file and never from the running program.</summary>
internal sealed record AppInfo(string Id, string Name, ImageSource? Icon)
{
    private static readonly Dictionary<string, AppInfo> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly AppInfo Unknown = new("", "Unknown app", null);

    public static AppInfo Of(nint window)
    {
        if (Desktop.ProgramOf(window) is not { } path) return Unknown;
        if (!Known.TryGetValue(path, out var app)) Known[path] = app = Read(path);
        return app;
    }

    private static AppInfo Read(string path)
    {
        var id = Path.GetFileNameWithoutExtension(path);
        string? name = null;
        try { name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return new AppInfo(id, string.IsNullOrEmpty(name) ? id : name, ReadIcon(path));
    }

    private static ImageSource? ReadIcon(string path)
    {
        const uint icon = 0x100;
        var info = new Native.FileInfo();
        Native.SHGetFileInfo(path, 0, ref info, System.Runtime.InteropServices.Marshal.SizeOf<Native.FileInfo>(), icon);
        if (info.Icon == 0) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { Native.DestroyIcon(info.Icon); }
    }
}
