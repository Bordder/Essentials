using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Essentials.Tools.VolumeMixer.UI;

/// <summary>
/// The short note after a shortcut. It is an ordinary window on top that never takes focus or clicks,
/// so it cannot show over a game in exclusive fullscreen.
/// </summary>
internal sealed class Message : Window
{
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _detail = new() { Margin = new Thickness(0, 2, 0, 0) };
    private readonly LevelMeter _meter = new() { Height = 4, Margin = new Thickness(0, 12, 0, 2) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.8) };

    public Message()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Width = 320;
        SizeToContent = SizeToContent.Height;
        UseLayoutRounding = true;
        Title = "Volume Mixer message";

        _title.SetResourceReference(StyleProperty, "HeadingText");
        _detail.SetResourceReference(StyleProperty, "MutedText");
        _meter.SetResourceReference(LevelMeter.TrackProperty, "LineBrush");
        _meter.SetResourceReference(LevelMeter.FillProperty, "AccentBrush");
        var face = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(20, 14, 20, 14),
            Child = new StackPanel { Children = { _title, _detail, _meter } },
        };
        face.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        face.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Content = face;

        SourceInitialized += (_, _) => PassClicksThrough();
        SizeChanged += (_, _) => Place();
        _timer.Tick += (_, _) => { _timer.Stop(); Hide(); };
    }

    public void Show(string title, string detail, double? level = null)
    {
        _title.Text = title;
        _detail.Text = detail;
        _meter.Visibility = level is null ? Visibility.Collapsed : Visibility.Visible;
        _meter.Level = level ?? 0;
        Place();
        Show();
        _timer.Stop();
        _timer.Start();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Bottom - ActualHeight - 48;
    }

    private void PassClicksThrough()
    {
        const int extendedStyle = -20;
        const int transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        var window = new WindowInteropHelper(this).Handle;
        _ = SetWindowLong(window, extendedStyle, GetWindowLong(window, extendedStyle) | transparent | toolWindow | noActivate);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);
}
