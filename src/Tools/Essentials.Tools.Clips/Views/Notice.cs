using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Essentials.Tools.Clips.Views;

/// <summary>
/// A short message in the corner of the main screen, so that a shortcut pressed in a game shows
/// it worked. It is an ordinary window that never takes focus or clicks. It does not hide from
/// screen capture: cheats do that, so anti-cheats look for it. It can therefore appear in a clip.
/// </summary>
internal sealed class Notice
{
    private readonly DispatcherTimer _timer = new();
    private Window? _window;
    private TextBlock _text = null!;
    private Border _mark = null!, _card = null!;

    public Notice() => _timer.Tick += (_, _) => { Close(); };

    public void Show(string message, bool isProblem)
    {
        // A new window each time, so an old message never flashes at the new size.
        Close();
        Create();
        _text.Text = message;
        _mark.SetResourceReference(Border.BackgroundProperty, isProblem ? "ProblemBrush" : "AccentBrush");
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _window!.Width = Math.Ceiling(_card.DesiredSize.Width);
        _window.Height = Math.Ceiling(_card.DesiredSize.Height);
        _window.Left = SystemParameters.WorkArea.Right - _window.Width - 20;
        _window.Top = SystemParameters.WorkArea.Top + 20;
        _window.Show();
        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(isProblem ? 6 : 2.5);
        _timer.Start();
    }

    private void Create()
    {
        _mark = new Border { Width = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 0, 12, 0) };
        _text = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, VerticalAlignment = VerticalAlignment.Center };
        _text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _text.SetResourceReference(TextBlock.FontFamilyProperty, "BodyFont");
        var row = new DockPanel();
        DockPanel.SetDock(_mark, Dock.Left);
        row.Children.Add(_mark);
        row.Children.Add(_text);
        _card = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(12, 11, 18, 11), Child = row };
        _card.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        _card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        _window = new Window
        {
            Title = "Essentials notice",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Topmost = true,
            Focusable = false,
            IsHitTestVisible = false,
            Content = _card,
        };
        _window.SourceInitialized += (_, _) =>
        {
            const int style = -20, layered = 0x80000, transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
            var handle = new WindowInteropHelper(_window).Handle;
            SetWindowLongPtr(handle, style, GetWindowLongPtr(handle, style) | layered | transparent | toolWindow | noActivate);
            // A solid window that clicks pass through. It has no per-pixel see-through parts, which costs a game less to show.
            SetLayeredWindowAttributes(handle, 0, 255, 2);
            // Windows 11 rounds the corners itself; Windows 10 ignores this.
            var round = 3;
            DwmSetWindowAttribute(handle, 33, ref round, 4);
        };
    }

    public void Close()
    {
        _timer.Stop();
        _window?.Close();
        _window = null;
    }

    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
