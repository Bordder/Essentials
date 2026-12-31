using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.GameOverlay;

/// <summary>
/// An ordinary see-through window that sits above others and lets every click through. It is not attached to the game,
/// so it cannot show over exclusive full screen. It is visible to screen capture and to anti-cheats on purpose.
/// </summary>
internal sealed class OverlayWindow : Window
{
    private const int ExtendedStyle = -20;
    private const nint Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;
    private const uint KeepSize = 0x1, DoNotActivate = 0x10;
    private const int FromEdge = 12;

    public OverlayWindow()
    {
        Title = "Essentials overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -10000; // Place moves it before anyone sees it
        Content = Panel;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(handle, ExtendedStyle, GetWindowLongPtr(handle, ExtendedStyle) | Transparent | ToolWindow | NoActivate);
        };
    }

    public OverlayPanel Panel { get; } = new();

    /// <summary>Works in physical pixels, because monitors can have different scaling.</summary>
    public void Place(PixelRect monitor, OverlayCorner corner)
    {
        if (!IsVisible) Show();
        UpdateLayout();
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var now)) return;
        var (width, height) = (now.Right - now.Left, now.Bottom - now.Top);
        var x = corner is OverlayCorner.TopLeft or OverlayCorner.BottomLeft ? monitor.Left + FromEdge : monitor.Right - FromEdge - width;
        var y = corner is OverlayCorner.TopLeft or OverlayCorner.TopRight ? monitor.Top + FromEdge : monitor.Bottom - FromEdge - height;
        SetWindowPos(handle, -1, x, y, 0, 0, KeepSize | DoNotActivate);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out PixelRect bounds);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
