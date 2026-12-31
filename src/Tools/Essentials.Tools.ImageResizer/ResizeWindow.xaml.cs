using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Essentials.ImageResizer;

namespace Essentials.Tools.ImageResizer;

/// <summary>
/// What a right-click opens. With a size it starts at once and shows only progress. Without one it asks.
/// It closes by itself when everything went well, and stays when there is something to read.
/// </summary>
public partial class ResizeWindow : Window
{
    private static readonly TimeSpan ReadingTime = TimeSpan.FromSeconds(2.5);

    private readonly ResizerModel _model;
    private bool _closed;

    public ResizeWindow(ResizerModel model, IReadOnlyList<string> files, SizePreset? size)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        MaxHeight = SystemParameters.WorkArea.Height;
        SourceInitialized += (_, _) => MatchTitleBar();
        Closed += (_, _) =>
        {
            _closed = true;
            model.Stop();
        };
        model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ResizerModel.IsRunning)) OnRunningChanged(); };
        Loaded += async (_, _) => await OpenAsync(files, size);
    }

    private bool _wasRunning;

    private async Task OpenAsync(IReadOnlyList<string> files, SizePreset? size)
    {
        if (size is not null)
        {
            _model.Selected = _model.Sizes.First(choice => choice.Preset == size);
            ShowOptions(false);
        }
        await _model.AddAsync(files);
        if (size is null || _closed) return;
        // Something to fix first, such as a save folder that was never chosen.
        if (_model.CanStart) await _model.StartAsync();
        else ShowOptions(true);
    }

    private void OnRunningChanged()
    {
        if (_model.IsRunning == _wasRunning) return;
        _wasRunning = _model.IsRunning;
        if (_wasRunning)
        {
            Notes.Visibility = Visibility.Collapsed;
            Bar.ShowsClose = false;
            return;
        }

        Bar.ShowsClose = true;
        var notes = _model.Files.Where(file => file.HasNote).ToArray();
        Notes.ItemsSource = notes;
        Notes.Visibility = notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_model.AllWell) _ = CloseSoonAsync();
    }

    private async Task CloseSoonAsync()
    {
        await Task.Delay(ReadingTime);
        // Wait while the person points at the window, because they may want "Show in folder".
        while (!_closed && IsMouseOver) await Task.Delay(500);
        if (!_closed && !_model.IsRunning) Close();
    }

    private void ShowOptions(bool show)
    {
        Options.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Bar.ShowsStart = show;
        Working.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Working.Text = $"{_model.Selected.Name}, {_model.Selected.Preset.Describe()}";
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void MatchTitleBar()
    {
        if (TryFindResource("PanelBrush") is not SolidColorBrush { Color: var back }) return;
        var handle = new WindowInteropHelper(this).Handle;
        var dark = back.R < 128 ? 1 : 0;
        var caption = back.R | back.G << 8 | back.B << 16;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
        _ = DwmSetWindowAttribute(handle, 35, ref caption, 4); // DWMWA_CAPTION_COLOR, ignored before Windows 11
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
