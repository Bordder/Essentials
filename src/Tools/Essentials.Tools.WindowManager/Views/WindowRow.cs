using System.Windows.Media;
using Essentials.Core;
using Essentials.Tools.WindowManager.Windows;

namespace Essentials.Tools.WindowManager.Views;

/// <summary>One open window in the list.</summary>
internal sealed class WindowRow : Observable
{
    private readonly AppInfo _app;

    public WindowRow(nint handle)
    {
        Handle = handle;
        _app = AppInfo.Of(handle);
        IsOurs = WindowManagerTool.IsOurs(handle);
        Refresh();
    }

    public nint Handle { get; }
    public bool IsOurs { get; }
    public string App => _app.Name;
    public ImageSource? Icon => _app.Icon;
    public string Title { get; private set; } = "";
    public string Size { get; private set; } = "";
    public bool IsPinned { get; private set; }
    public string PinText => IsPinned ? "Unpin" : "Pin";
    public string PinLabel => $"{PinText} {Title}";

    public void Refresh()
    {
        var title = Desktop.Title(Handle);
        var size = Native.IsIconic(Handle) ? "Minimised"
            : Native.IsZoomed(Handle) ? "Maximised"
            : Desktop.Metrics(Handle) is { } now ? $"{now.Visible.Width} × {now.Visible.Height}" : "";
        var pinned = Desktop.IsPinned(Handle);
        if ((title, size, pinned) == (Title, Size, IsPinned)) return;
        (Title, Size, IsPinned) = (title, size, pinned);
        Raise(string.Empty); // Everything.
    }
}
