using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Essentials.Telemetry;

namespace Essentials.Tools.Benchmark;

/// <summary>The result in the corner of the screen after a game quits. It never takes the keyboard, and leaves by itself.</summary>
public partial class SessionCard : Window
{
    private const double Gap = 16;
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromSeconds(20) };

    public SessionCard(GameSession session, GameSession? before)
    {
        InitializeComponent();
        Game.Text = session.Game;
        Played.Text = $"Played for {SessionText.Length(session.PlayedSeconds)}";
        if (session.Fps is { } fps)
        {
            Number("Average FPS", fps.AverageFps.ToString("0", CultureInfo.InvariantCulture));
            Number("1% low", fps.Low1Fps.ToString("0", CultureInfo.InvariantCulture));
            Number("Worst stutter", fps.Worst.FirstOrDefault() is { } worst ? $"{worst.Ms:0} ms" : "None");
        }
        if (session.HottestGpu is { } gpu) Number("Graphics peak", $"{gpu:0} °C");
        if (session.HottestCpu is { } cpu) Number("Processor peak", $"{cpu:0} °C");
        Message.Text = string.Join(" ", new[] { SessionText.WhyNoFps(session.FpsMissing), SessionComparison.Headline(session, before) }.OfType<string>());
        if (Message.Text.Length == 0) Message.Visibility = Visibility.Collapsed;
        if (session.FpsMissing == FpsMissing.NoPermission) Details.Content = "Add FPS next time";

        _leave.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _leave.Stop();
        MouseLeave += (_, _) => _leave.Start();
        Closed += (_, _) => _leave.Stop();
        Loaded += (_, _) => _leave.Start();
        SizeChanged += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            (Left, Top) = (area.Right - ActualWidth - Gap, area.Bottom - ActualHeight - Gap);
        };
    }

    public event Action? Opened;

    private void Number(string name, string value)
    {
        var big = new TextBlock { Text = value, FontSize = 22 };
        big.SetResourceReference(StyleProperty, "HeadingText");
        big.FontSize = 22;
        var small = new TextBlock { Text = name, FontSize = 12, LineHeight = 16, TextWrapping = TextWrapping.NoWrap };
        small.SetResourceReference(StyleProperty, "MutedText");
        Numbers.Children.Add(new StackPanel { Children = { big, small } });
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnDetailsClick(object sender, RoutedEventArgs e)
    {
        Close();
        Opened?.Invoke();
    }

    /// <summary>Clicking it must not take the keyboard from whatever the person does next.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        const int ExtendedStyle = -20, NoActivate = 0x08000000, ToolWindow = 0x80;
        var window = new WindowInteropHelper(this).Handle;
        _ = SetWindowLongPtr(window, ExtendedStyle, GetWindowLongPtr(window, ExtendedStyle) | NoActivate | ToolWindow);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
