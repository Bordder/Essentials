using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Essentials.Tools.WindowManager.Logic;
using Essentials.Tools.WindowManager.Windows;

namespace Essentials.Tools.WindowManager.Views;

/// <summary>A see-through window that clicks pass through and that never takes focus from what you are doing.</summary>
internal abstract class PassiveWindow : Window
{
    protected PassiveWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Topmost = true;
    }

    protected nint Handle => new WindowInteropHelper(this).EnsureHandle();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var style = Native.GetWindowLongPtr(Handle, Native.GwlExStyle);
        Native.SetWindowLongPtr(Handle, Native.GwlExStyle,
            (nint)(style | Native.WsExTransparent | Native.WsExNoActivate | Native.WsExToolWindow));
    }

    /// <summary>Places this in real pixels. Twice, because arriving on a screen with other scaling resizes it.</summary>
    protected void PlaceAt(PixelRect area)
    {
        for (var i = 0; i < 2; i++)
            Native.SetWindowPos(Handle, Native.Topmost, area.X, area.Y, area.Width, area.Height, Native.SwpNoActivate | Native.SwpNoOwnerZOrder);
    }
}
