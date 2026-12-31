using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Essentials.Tools.Screenshots;

/// <summary>A short message in the corner. It never takes the focus or clicks from what the person is doing.</summary>
internal sealed class Toast : Window
{
    private const double Gap = 20;
    private static Toast? s_current;

    private readonly TextBlock _text;
    private readonly DispatcherTimer _timer = new();

    private Toast()
    {
        Title = "Screenshots message";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 420;
        _text = new TextBlock { Margin = new Thickness(18, 12, 18, 12) };
        _text.SetResourceReference(StyleProperty, "BodyText");
        var panel = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = _text };
        panel.SetResourceReference(Border.BackgroundProperty, "RaisedBrush");
        panel.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Content = panel;

        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var style = Native.GetWindowLong(handle, Native.ExtendedStyle);
            Native.SetWindowLong(handle, Native.ExtendedStyle, style | Native.StyleTransparent | Native.StyleToolWindow | Native.StyleNoActivate);
        };
        SizeChanged += (_, _) => Place();
        _timer.Tick += (_, _) => HideCurrent();
    }

    public static void Show(string text, TimeSpan time)
    {
        s_current ??= new Toast();
        s_current._text.Text = text;
        s_current._timer.Stop();
        s_current._timer.Interval = time;
        s_current._timer.Start();
        s_current.Show();
        s_current.Place();
    }

    public static void HideCurrent()
    {
        if (s_current is not { } toast) return;
        s_current = null;
        toast._timer.Stop();
        toast.Close();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - Gap;
        Top = area.Bottom - ActualHeight - Gap;
    }
}
