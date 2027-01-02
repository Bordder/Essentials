using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.GameOverlay;

public partial class GameOverlayView : UserControl
{
    private static readonly (string Text, OverlayItem Item)[] Choices =
    [
        ("Frame rate (FPS)", OverlayItem.Fps), ("1% low", OverlayItem.Low1), ("Frame time", OverlayItem.FrameTime), ("Frame time graph", OverlayItem.Graph),
        ("Graphics load", OverlayItem.GpuLoad), ("Graphics temperature", OverlayItem.GpuTemperature), ("Graphics power", OverlayItem.GpuPower),
        ("Graphics clock", OverlayItem.GpuClock), ("Video memory", OverlayItem.VideoMemory),
        ("Processor load", OverlayItem.CpuLoad), ("Processor temperature", OverlayItem.CpuTemperature), ("Processor power", OverlayItem.CpuPower),
        ("Processor clock", OverlayItem.CpuClock), ("Memory", OverlayItem.Memory), ("Clock", OverlayItem.Time),
    ];

    // Example numbers for the preview, so every item can be judged without a game.
    private static readonly KeyFigures Example = new()
    {
        GpuLoad = 97, GpuTemperature = 66, GpuPower = 188, GpuClock = 2610, VideoMemoryUsed = 6246, CpuLoad = 45, CpuTemperature = 72, CpuPower = 88,
        CpuClock = 4650, MemoryUsed = 15360,
    };
    private static readonly LiveFrames ExampleFrames = new(142, 7, 98, [.. Enumerable.Range(0, 160).Select(i => i is 60 or 118 ? 17.0 : 7 + Math.Sin(i * 1.7) * 0.7)]);

    private readonly GameOverlayTool _tool;

    public GameOverlayView(GameOverlayTool tool)
    {
        _tool = tool;
        InitializeComponent();
        var s = tool.Settings;

        foreach (var (text, item) in Choices)
        {
            var box = new CheckBox { Content = text, IsChecked = s.Items.Contains(item) };
            box.Click += (_, _) =>
            {
                s.Items.Remove(item);
                if (box.IsChecked == true) s.Items.Add(item);
                Apply();
            };
            Items.Children.Add(box);
        }

        Choose(Shape, [("List", OverlayShape.List), ("Bar", OverlayShape.Bar)], s.Shape, v => s.Shape = v);
        Choose(Corner, [("Top left", OverlayCorner.TopLeft), ("Top right", OverlayCorner.TopRight), ("Bottom left", OverlayCorner.BottomLeft), ("Bottom right", OverlayCorner.BottomRight)], s.Corner, v => s.Corner = v);
        Choose(Colour, [("Yellow", "#F5C518"), ("White", "#F1F3F4"), ("Green", "#7BE38B"), ("Blue", "#7CC4FF"), ("Orange", "#FFB067")], s.LabelColour, v => s.LabelColour = v);
        Choose(Rate, [("Once a second", 1), ("Twice a second", 2), ("4 times a second", 4)], s.UpdatesPerSecond, v => s.UpdatesPerSecond = v);
        Choose(When, [("Always, on the desktop and in every program", OverlayWhen.Always), ("Only when a program fills the screen", OverlayWhen.FullScreen)], s.Shows, v => s.Shows = v);
        Slide(SizeSlider, s.Size, v => { s.Size = v; SizeText.Text = $"Size {v:0}%"; });
        Slide(BackSlider, s.Background, v => { s.Background = v; BackText.Text = $"Backdrop {v:0}%"; });
        Slide(WarnSlider, s.WarnAt, v => { s.WarnAt = v; WarnText.Text = $"Red from {v:0} °C"; });
        Labels.IsChecked = s.ShowLabels;
        Labels.Click += (_, _) => { s.ShowLabels = Labels.IsChecked == true; Apply(); };
        AtStart.IsChecked = s.OnAtStart;
        AtStart.Click += (_, _) => { s.OnAtStart = AtStart.IsChecked == true; tool.Save(); };
        Allow.IsChecked = s.AllowWithAntiCheat;
        Allow.Click += (_, _) => { s.AllowWithAntiCheat = Allow.IsChecked == true; Apply(); };
        Shortcut.Text = s.Shortcut.Length == 0 ? "None" : s.Shortcut;
        Shortcut.Chosen = text =>
        {
            if (!tool.SetShortcut(text)) return false;
            tool.Save();
            return true;
        };

        Loaded += (_, _) =>
        {
            tool.Controller.Changed += ShowStatus;
            TelemetryService.Shared.Changed += ShowMissing;
            TelemetryService.Shared.Updated += ShowMissing;
            ShowStatus();
            ShowPreview();
            ShowMissing();
        };
        Unloaded += (_, _) =>
        {
            tool.Controller.Changed -= ShowStatus;
            TelemetryService.Shared.Changed -= ShowMissing;
            TelemetryService.Shared.Updated -= ShowMissing;
            tool.Save();
        };
    }

    private void Choose<T>(ComboBox box, (string Text, T Value)[] choices, T value, Action<T> set)
    {
        box.ItemsSource = choices.Select(c => c.Text);
        box.SelectedIndex = Math.Max(0, Array.FindIndex(choices, c => Equals(c.Value, value)));
        box.SelectionChanged += (_, _) => { set(choices[box.SelectedIndex].Value); Apply(); };
    }

    private void Slide(Slider slider, double value, Action<double> set)
    {
        slider.Value = value;
        set(slider.Value);
        slider.ValueChanged += (_, _) => { set(slider.Value); Apply(save: false); };
    }

    private void Apply(bool save = true)
    {
        if (save) _tool.Save(); // sliders move many times a second, so they are saved when the page closes
        _tool.Controller.ApplySettings();
        ShowPreview();
        ShowMissing();
        ShowStatus();
    }

    private void ShowPreview()
    {
        var s = _tool.Settings;
        Preview.Show(s, OverlayContent.Build(s.Items, ExampleFrames, Example, s.WarnAt), ExampleFrames.Recent);
        PreviewBox.HorizontalAlignment = s.Corner is OverlayCorner.TopLeft or OverlayCorner.BottomLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        PreviewBox.VerticalAlignment = s.Corner is OverlayCorner.TopLeft or OverlayCorner.TopRight ? VerticalAlignment.Top : VerticalAlignment.Bottom;
    }

    /// <summary>Explains every dash on the overlay, and offers the switch for the one that needs it.</summary>
    private void ShowMissing()
    {
        var telemetry = TelemetryService.Shared;
        var items = _tool.Settings.Items;
        DriverBox.Visibility = items.Contains(OverlayItem.CpuTemperature) || telemetry.DriverState != FeatureState.Off ? Visibility.Visible : Visibility.Collapsed;
        (DriverTitle.Text, DriverText.Text, DriverButton.Content) = telemetry.DriverAdvice;
        DriverSite.Visibility = telemetry.DriverState == FeatureState.On && telemetry.DriverInstalled == false ? Visibility.Visible : Visibility.Collapsed;

        var missing = telemetry.Readings.Count == 0 || !_tool.Controller.IsOn ? [] : OverlayContent.Missing(items, telemetry.Figures)
            .Where(i => i != OverlayItem.CpuTemperature).Select(i => Choices.First(c => c.Item == i).Text.ToLowerInvariant()).ToArray();
        ItemsHint.Text = missing.Length == 0 ? "" : $"This PC doesn't report {string.Join(", ", missing)}, so the overlay shows a dash there.";
    }

    private void ShowStatus()
    {
        var telemetry = TelemetryService.Shared;
        var controller = _tool.Controller;
        PowerButton.Content = controller.IsOn ? "Turn off" : "Turn on overlay";
        var framesFailed = controller.IsOn && _tool.Settings.NeedsFrames && telemetry.FrameState == FeatureState.Failed;
        RetryButton.Visibility = framesFailed || controller.HoldsBackFrames ? Visibility.Visible : Visibility.Collapsed;
        GameNote.Text = controller.Game is { } game ? $"The profile for {game} is in charge until you quit it. What you change below counts after that." : "";
        GameNote.Visibility = controller.Game is null ? Visibility.Collapsed : Visibility.Visible;
        Status.Text = controller switch
        {
            { IsOn: false } when _tool.Settings.NeedsFrames => "Windows asks for permission, because only administrators may read frame rates. Turn it on before you start a game.",
            { IsOn: false } => "",
            { HiddenFor: { } antiCheat } => $"Hidden, because {antiCheat.Name} is running. See Online games below.",
            { HoldsBackFrames: true } => "Showing hardware only. Windows has to allow the frame rate first, and that question would have covered your game.",
            _ when framesFailed => $"Showing hardware only. {telemetry.FrameProblem}",
            _ when _tool.Settings.NeedsFrames && telemetry.FrameState == FeatureState.Starting => "Starting. Windows may ask for permission.",
            { IsOn: true } when _tool.Settings.Shows == OverlayWhen.FullScreen => "On. It shows when a program fills the screen.",
            _ => "On. It stays on until you turn it off or exit Essentials.",
        };
    }

    private void OnPowerClick(object sender, RoutedEventArgs e) => _tool.Controller.Toggle();

    private async void OnDriverClick(object sender, RoutedEventArgs e) => await TelemetryService.Shared.SwitchDriverAsync();

    private void OnDriverSiteClick(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://pawnio.eu/") { UseShellExecute = true })?.Dispose();

    private void OnRetryClick(object sender, RoutedEventArgs e) => _tool.Controller.RetryFrames();
}
