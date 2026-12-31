using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Essentials.Tools.WindowManager.Logic;
using Essentials.Tools.WindowManager.Windows;

namespace Essentials.Tools.WindowManager.Views;

/// <summary>A short message for shortcuts, which otherwise give no sign that they worked.</summary>
internal sealed class Toast : PassiveWindow
{
    private const int DistanceFromEdge = 48;
    private readonly TextBlock _text = new() { MaxWidth = 460 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.8) };

    public Toast()
    {
        Title = "Essentials message";
        SizeToContent = SizeToContent.WidthAndHeight;
        _text.SetResourceReference(StyleProperty, "BodyText");
        var border = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(18, 11, 18, 11), Child = _text };
        border.SetResourceReference(Border.BackgroundProperty, "RaisedBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Content = border;
        _timer.Tick += (_, _) => { _timer.Stop(); Hide(); };
    }

    public void Say(string message, PixelRect workArea)
    {
        _timer.Stop();
        Hide(); // A see-through window that grows while it shows can be drawn cut off.
        _text.Text = message;
        Show();
        // Twice, because the size in pixels changes when it arrives on a screen with other scaling.
        for (var i = 0; i < 2; i++)
        {
            UpdateLayout();
            if (!Native.GetWindowRect(Handle, out var rect)) break;
            var size = rect.ToPixels();
            Native.SetWindowPos(Handle, Native.Topmost, workArea.X + (workArea.Width - size.Width) / 2, workArea.Bottom - size.Height - DistanceFromEdge,
                0, 0, Native.SwpNoSize | Native.SwpNoActivate | Native.SwpNoOwnerZOrder);
        }
        _timer.Start();
    }
}
