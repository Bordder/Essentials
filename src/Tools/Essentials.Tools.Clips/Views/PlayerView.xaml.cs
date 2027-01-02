using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Essentials.Tools.Clips.Engine;
using Essentials.Tools.Clips.Windows;

namespace Essentials.Tools.Clips.Views;

/// <summary>Plays one file, and saves a part of it as a new clip.</summary>
public partial class PlayerView : UserControl, IDisposable
{
    private const string PlayIcon = "M7 4L19 12L7 20Z", PauseIcon = "M8 5V19 M16 5V19", AgainIcon = "M5 12A7 7 0 1 0 8 6.3 M8 2.5V6.5H12";

    private sealed record KindChoice(string Name, ExportKind Kind, long MaxBytes = 0) { public override string ToString() => Name; }
    private sealed record SizeChoice(string Name, int Height) { public override string ToString() => Name; }

    private readonly ClipsController _controller;
    private readonly Player _player;
    private readonly string _path;
    private WriteableBitmap? _bitmap;
    private Window? _full;
    private CancellationTokenSource? _export;
    private bool _resumeAfterDrag, _muted, _disposed, _dragging;
    private bool _subtitlesOn = true;
    private int? _subtitleTrack;
    private Point _lastPointer;
    private long _pointerMoved = Stopwatch.GetTimestamp();

    public event Action? CloseRequested;

    public PlayerView(ClipsController controller, Player player)
    {
        _controller = controller;
        _player = player;
        var path = _path = player.Details.Path;
        InitializeComponent();

        var details = _player.Details;
        FileName.Text = Path.GetFileName(path);
        FileName.ToolTip = path;
        FileDetails.Text = Describe(details);
        StageText.Text = details.HasVideo ? "" : "Sound only";
        Screen.LayoutTransform = new RotateTransform(details.Rotation);
        Timeline.Duration = details.Duration;
        Timeline.Scrubbed += OnScrubbed;
        Timeline.RangeChanged += ShowExport;
        Volume.Value = controller.Settings.PlayerVolume * 100;
        ApplyVolume();

        Kind.ItemsSource = new[]
        {
            new KindChoice("Same quality, fast", ExportKind.Copy),
            new KindChoice("Exact cut", ExportKind.Encode),
            new KindChoice("Fit in 10 MB", ExportKind.FitSize, 10_000_000),
            new KindChoice("Fit in 50 MB", ExportKind.FitSize, 50_000_000),
            new KindChoice("GIF, no sound", ExportKind.Gif),
        };
        Kind.SelectedIndex = 0;
        NoSound.IsEnabled = details.Audio.Count > 0;
        NoSound.Click += (_, _) => ShowExport();
        if (details.Duration <= 0 || !details.HasVideo) ExportCard.Visibility = Visibility.Collapsed;

        Root.PreviewKeyDown += OnKey;
        Root.PreviewMouseMove += OnPointer;
        Stage.SizeChanged += (_, _) => ReportSize();
        // In a narrow window the length would push the time under the volume, so only the time stays.
        Root.SizeChanged += (_, e) =>
        {
            _narrow = e.NewSize.Width < 540;
            Volume.Width = _narrow ? 56 : 84;
        };
        Loaded += OnLoaded;
        // Closing the window only hides it when Essentials stays by the clock, and Settings covers this page.
        IsVisibleChanged += (_, _) => { if (!IsVisible) _player.Pause(); WatchFrames(); };
    }

    private void WatchFrames()
    {
        CompositionTarget.Rendering -= OnFrame;
        if (IsVisible && !_disposed) CompositionTarget.Rendering += OnFrame;
    }

    private bool _narrow;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        WatchFrames();
        Root.Focus();
        ReportSize();
        _player.Play();
    }

    private static string Describe(MediaDetails details)
    {
        var parts = new List<string>();
        if (details.HasVideo) parts.Add($"{details.Width} × {details.Height}");
        if (details.FrameRate > 0) parts.Add($"{details.FrameRate:0.##} fps");
        if (details.VideoCodec.Length > 0) parts.Add(details.VideoCodec);
        if (details.AudioCodec.Length > 0) parts.Add(details.AudioCodec);
        if (details.IsHdr) parts.Add("HDR, colours will look pale here");
        return string.Join(", ", parts);
    }

    // ---- Every screen refresh ----

    private void OnFrame(object? sender, EventArgs e)
    {
        using (var picture = _player.TakePicture())
            if (picture is not null) Draw(picture);

        var position = _player.Position;
        if (!Timeline.IsDragging) Timeline.Position = position;
        SetText(Clock, _narrow ? ClipMath.Clock(position, true) : $"{ClipMath.Clock(position, true)} / {ClipMath.Clock(_player.Duration)}");
        var icon = _player.IsPlaying ? PauseIcon : _player.HasEnded ? AgainIcon : PlayIcon;
        if (!Equals(PlayButton.Tag, icon))
        {
            PlayButton.Tag = icon;
            PlayButton.ToolTip = _player.IsPlaying ? "Pause (Space)" : "Play (Space)";
            System.Windows.Automation.AutomationProperties.SetName(PlayButton, _player.IsPlaying ? "Pause" : "Play");
        }
        if (_player.Error is { } problem) SetText(StageText, problem);

        var subtitle = _subtitlesOn ? _player.SubtitleAt(position) : null;
        SubtitleBox.Visibility = subtitle is null ? Visibility.Collapsed : Visibility.Visible;
        SetText(SubtitleText, subtitle ?? "");
        HideControlsWhenIdle();
    }

    private static void SetText(TextBlock block, string text) { if (block.Text != text) block.Text = text; }

    private void Draw(Picture picture)
    {
        if (_bitmap is null || _bitmap.PixelWidth != picture.Width || _bitmap.PixelHeight != picture.Height)
        {
            _bitmap = new WriteableBitmap(picture.Width, picture.Height, 96, 96, PixelFormats.Bgr32, null);
            Screen.Source = _bitmap;
        }
        _bitmap.WritePixels(new Int32Rect(0, 0, picture.Width, picture.Height), picture.Pixels, picture.Stride * picture.Height, picture.Stride);
    }

    private void ReportSize()
    {
        var scale = VisualTreeHelper.GetDpi(Stage);
        _player.SetViewSize((int)Math.Ceiling(Stage.ActualWidth * scale.DpiScaleX), (int)Math.Ceiling(Stage.ActualHeight * scale.DpiScaleY));
        // A paused picture was made for the old size. Make it again so it stays sharp.
        if (!_player.IsPlaying && _bitmap is not null) _player.Seek(_player.Position);
    }

    // ---- Controls ----

    private void TogglePlay() { if (_player.IsPlaying) _player.Pause(); else _player.Play(); }
    private void OnPlay(object sender, RoutedEventArgs e) => TogglePlay();
    private void OnStepBack(object sender, RoutedEventArgs e) => _player.Step(-1);
    private void OnStepForward(object sender, RoutedEventArgs e) => _player.Step(1);
    private void OnBack(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void OnStageClick(object sender, MouseButtonEventArgs e)
    {
        Root.Focus();
        if (e.ClickCount == 2) { ToggleFullScreen(); TogglePlay(); }
        else TogglePlay();
    }

    private void OnScrubbed(double time, bool done)
    {
        if (!_dragging)
        {
            _dragging = true;
            _resumeAfterDrag = _player.IsPlaying;
            _player.Pause();
        }
        _player.Seek(time, exact: done);
        if (!done) return;
        _dragging = false;
        if (_resumeAfterDrag) _player.Play();
    }

    private void OnMute(object sender, RoutedEventArgs e) { _muted = !_muted; ApplyVolume(); }

    private void OnVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsInitialized || _player is null) return;
        _muted = false;
        _controller.Settings.PlayerVolume = Volume.Value / 100;
        ApplyVolume();
    }

    private void ApplyVolume()
    {
        _player.Volume = _muted ? 0 : (float)(Volume.Value / 100);
        MuteButton.Tag = _muted || Volume.Value == 0 ? "M4 9H8L13 5V19L8 15H4Z M16 9.5L21 14.5 M21 9.5L16 14.5" : "M4 9H8L13 5V19L8 15H4Z M16.5 9A4.5 4.5 0 0 1 16.5 15";
        MuteButton.ToolTip = _muted ? "Sound on (M)" : "Mute (M)";
        Volume.ToolTip = $"{Volume.Value:0}%";
    }

    private void OnOptions(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = OptionsButton, Placement = PlacementMode.Top };
        var speed = new MenuItem { Header = "Speed" };
        foreach (var value in new[] { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 2 })
            Add(speed, value == 1 ? "Normal" : $"{value:0.##}×", _player.Speed == value, () => _player.Speed = value);
        menu.Items.Add(speed);

        var details = _player.Details;
        if (details.Audio.Count > 1)
        {
            var audio = new MenuItem { Header = "Sound track" };
            foreach (var track in details.Audio) Add(audio, track.Label, track.Stream == _player.AudioTrack, () => _player.SelectAudio(track.Stream));
            menu.Items.Add(audio);
        }
        if (details.Subtitles.Count > 0 || _player.HasSidecarSubtitles)
        {
            var subtitles = new MenuItem { Header = "Subtitles" };
            Add(subtitles, "Off", !_subtitlesOn || !_player.HasSidecarSubtitles && _subtitleTrack is null, () =>
            {
                _subtitlesOn = false;
                if (_subtitleTrack is not null) { _subtitleTrack = null; _player.SelectSubtitles(null); }
            });
            if (_player.HasSidecarSubtitles) Add(subtitles, "From the .srt file", _subtitlesOn, () => _subtitlesOn = true);
            else foreach (var track in details.Subtitles)
                Add(subtitles, track.Label, _subtitlesOn && track.Stream == _subtitleTrack, () => { _subtitlesOn = true; _subtitleTrack = track.Stream; _player.SelectSubtitles(track.Stream); });
            menu.Items.Add(subtitles);
        }
        menu.IsOpen = true;

        static void Add(MenuItem parent, string text, bool isChecked, Action chosen)
        {
            var item = new MenuItem { Header = text, IsChecked = isChecked };
            item.Click += (_, _) => chosen();
            parent.Items.Add(item);
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        // Let an open list and typed text have their keys.
        if (e.OriginalSource is ComboBoxItem or ComboBox or TextBox || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
        var shift = Keyboard.Modifiers == ModifierKeys.Shift;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Space or Key.K: TogglePlay(); break;
            case Key.Left: _player.Seek(_player.Position - (shift ? 1 : 5)); break;
            case Key.Right: _player.Seek(_player.Position + (shift ? 1 : 5)); break;
            case Key.OemComma: _player.Step(-1); break;
            case Key.OemPeriod: _player.Step(1); break;
            case Key.Up: Volume.Value += 5; break;
            case Key.Down: Volume.Value -= 5; break;
            case Key.Home: _player.Seek(0); break;
            case Key.End: _player.Seek(_player.Duration); break;
            case Key.M: OnMute(this, e); break;
            case Key.I: OnSetStart(this, e); break;
            case Key.O: OnSetEnd(this, e); break;
            case Key.S: OnSnapshot(this, e); break;
            case Key.F or Key.F11: ToggleFullScreen(); break;
            case Key.Escape when _full is not null: ToggleFullScreen(); break;
            case Key.Escape: CloseRequested?.Invoke(); break;
            default: e.Handled = false; break;
        }
    }

    // ---- Full screen ----

    private void OnFullScreen(object sender, RoutedEventArgs e) => ToggleFullScreen();

    private void ToggleFullScreen()
    {
        if (_full is { } window)
        {
            _full = null;
            window.Content = null;
            window.Close();
            Content = Root;
            foreach (var hidden in new FrameworkElement[] { TopBar, ExportCard }) hidden.Visibility = Visibility.Visible;
            if (!_player.Details.HasVideo) ExportCard.Visibility = Visibility.Collapsed;
            Grid.SetRow(Stage, 1);
            Grid.SetRowSpan(Stage, 1);
            Stage.CornerRadius = new CornerRadius(8);
            Controls.Background = null;
            Controls.Padding = new Thickness(0, 8, 0, 0);
            Controls.Visibility = Visibility.Visible;
            Root.Cursor = null;
            Root.Focus();
            return;
        }

        var owner = Window.GetWindow(this);
        Content = null;
        TopBar.Visibility = ExportCard.Visibility = Visibility.Collapsed;
        // The picture fills everything and the controls lie over it.
        Grid.SetRow(Stage, 0);
        Grid.SetRowSpan(Stage, 4);
        Stage.CornerRadius = default;
        Controls.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        Controls.Padding = new Thickness(20, 8, 20, 10);
        _full = new Window
        {
            Title = FileName.Text,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Background = Brushes.Black,
            Content = Root,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        if (owner is not null)
        {
            // Maximising picks the screen that the window is on, so start inside the app's window.
            _full.Owner = owner;
            _full.Left = owner.WindowState == WindowState.Maximized ? owner.RestoreBounds.Left + 20 : owner.Left + 20;
            _full.Top = owner.WindowState == WindowState.Maximized ? owner.RestoreBounds.Top + 20 : owner.Top + 20;
        }
        _full.Loaded += (_, _) => { if (_full is not null) _full.WindowState = WindowState.Maximized; Root.Focus(); };
        _full.Closed += (_, _) => { if (_full is not null) ToggleFullScreen(); }; // Alt+F4
        _pointerMoved = Stopwatch.GetTimestamp();
        _full.Show();
    }

    private void OnPointer(object sender, MouseEventArgs e)
    {
        var at = e.GetPosition(Root);
        if ((at - _lastPointer).Length < 2) return; // Layout changes also raise this event.
        _lastPointer = at;
        _pointerMoved = Stopwatch.GetTimestamp();
    }

    private void HideControlsWhenIdle()
    {
        if (_full is null) return;
        var show = !_player.IsPlaying || Controls.IsMouseOver || Stopwatch.GetElapsedTime(_pointerMoved).TotalSeconds < 2.5;
        Controls.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Root.Cursor = show ? null : Cursors.None;
        SubtitleBox.Margin = new Thickness(20, 0, 20, show ? Controls.ActualHeight + 14 : 40);
    }

    // ---- Saving ----

    private void OnSetStart(object sender, RoutedEventArgs e) => Timeline.Start = _player.Position;
    private void OnSetEnd(object sender, RoutedEventArgs e) => Timeline.End = _player.Position;

    private void OnKind(object sender, SelectionChangedEventArgs e)
    {
        if (Kind.SelectedItem is not KindChoice choice) return;
        var height = _player.Details.Height;
        SizeChoice[] sizes = choice.Kind == ExportKind.Gif
            ? [new("360p", 360), new("480p", 480), new("240p", 240)]
            : [new("Original", 0), .. new[] { 1440, 1080, 720, 480 }.Where(h => h < height).Select(h => new SizeChoice($"{h}p", h))];
        if (choice.Kind == ExportKind.FitSize) sizes[0] = new("Best fit", 0);
        Size.ItemsSource = sizes;
        Size.SelectedIndex = 0;
        Size.IsEnabled = choice.Kind != ExportKind.Copy;
        ShowExport();
    }

    private void ShowExport()
    {
        if (_export is not null || Kind.SelectedItem is not KindChoice choice) return;
        var length = Timeline.End - Timeline.Start;
        NoSound.Visibility = choice.Kind == ExportKind.Gif ? Visibility.Collapsed : Visibility.Visible;
        var what = $"Saves {ClipMath.Clock(Timeline.Start, true)} to {ClipMath.Clock(Timeline.End, true)} ({ClipMath.Clock(length, true)}) as a new file. ";
        ExportText.Text = what + choice.Kind switch
        {
            ExportKind.Copy => "Can start up to a second early on your own clips, and more on other videos.",
            ExportKind.Encode => "Starts and ends on the exact frame. Takes longer.",
            ExportKind.FitSize => "The longer the part, the lower the quality.",
            _ => length > 30 ? "A GIF can be 30 seconds at most, so choose a shorter part." : "Large for its quality. Best for a few seconds.",
        };
        SaveButton.IsEnabled = choice.Kind != ExportKind.Gif || length <= 30;
    }

    private async void OnSaveClip(object sender, RoutedEventArgs e)
    {
        if (_export is { } running) { running.Cancel(); return; }
        if (Kind.SelectedItem is not KindChoice choice) return;
        var folder = _controller.Settings.Folder;
        var extension = choice.Kind switch { ExportKind.Gif => ".gif", ExportKind.Copy => CopyExtension(_path), _ => ".mp4" };
        var options = new ExportOptions
        {
            Source = _path,
            Target = ClipMath.Unused(Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(_path)} clip{extension}")),
            Start = Timeline.Start,
            End = Timeline.End,
            Kind = choice.Kind,
            MaxHeight = (Size.SelectedItem as SizeChoice)?.Height ?? 0,
            MaxBytes = choice.MaxBytes,
            Mute = NoSound.IsChecked == true,
            Log = message => _controller.Log(message),
        };
        using var busy = Core.Work.Begin("Clips is saving a clip");
        _export = new CancellationTokenSource();
        SaveButton.Content = "Cancel";
        ExportProgress.Value = 0;
        ExportProgress.Visibility = Visibility.Visible;
        ExportText.Text = "Saving…";
        var progress = new Progress<double>(value => ExportProgress.Value = value);
        string result;
        try
        {
            Directory.CreateDirectory(folder);
            var path = await Task.Run(() => Exporter.Run(options, progress, _export.Token));
            result = $"Saved \"{Path.GetFileName(path)}\", {ClipMath.Bytes(new FileInfo(path).Length)}. It is in your clips.";
        }
        catch (OperationCanceledException) { result = "Cancelled. Nothing was saved."; }
        catch (Exception error) when (error is MediaException or IOException or UnauthorizedAccessException)
        {
            _controller.Log("Export failed", error);
            result = error.Message;
        }
        _export.Dispose();
        _export = null;
        SaveButton.Content = "Save clip";
        ExportProgress.Visibility = Visibility.Collapsed;
        ExportText.Text = result;
    }

    /// <summary>A copied clip keeps its kind of file, except old ones that are better off in MKV, which holds anything.</summary>
    private static string CopyExtension(string path) => Path.GetExtension(path).ToLowerInvariant() is var extension and (".mp4" or ".mkv" or ".mov" or ".m4v" or ".webm") ? extension : ".mkv";

    private async void OnSnapshot(object sender, RoutedEventArgs e)
    {
        if (!_player.Details.HasVideo) return;
        var (time, folder) = (_player.Position, _controller.Settings.Folder);
        try
        {
            var target = await Task.Run(() =>
            {
                var still = StillPicture.Grab(_path, time, 0, 0) ?? throw new MediaException("There is no picture here.");
                Directory.CreateDirectory(folder);
                var path = ClipMath.Unused(Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(_path)} {ClipMath.Clock(time, true).Replace(':', '.')}.png"));
                var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(ClipItem.ToImage(still)) } };
                using var file = File.Create(path);
                encoder.Save(file);
                return path;
            });
            if (_export is null) ExportText.Text = $"Saved the picture as \"{Path.GetFileName(target)}\" in your clips folder.";
        }
        catch (Exception error) when (error is MediaException or IOException or UnauthorizedAccessException) { if (_export is null) ExportText.Text = error.Message; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CompositionTarget.Rendering -= OnFrame;
        _export?.Cancel();
        if (_full is { } window) { _full = null; window.Content = null; window.Close(); }
        _controller.Save();
        _player.Dispose();
    }
}
