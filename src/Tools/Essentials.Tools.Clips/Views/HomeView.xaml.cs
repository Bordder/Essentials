using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Essentials.Tools.Clips.Engine;
using Essentials.Tools.Clips.Windows;
using Microsoft.Win32;

namespace Essentials.Tools.Clips.Views;

/// <summary>The recorder and the library of clips.</summary>
public partial class HomeView : UserControl
{
    private const int MostClips = 200;
    private const int CustomChoice = -1;

    private sealed record Choice<T>(string Name, T Value) { public override string ToString() => Name; }

    private readonly ClipsController _controller;
    private readonly ObservableCollection<ClipItem> _clips = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(66) };
    private CancellationTokenSource _pictures = new();
    private bool _filling;

    public event Action<string>? OpenRequested, SendRequested;

    public HomeView(ClipsController controller)
    {
        _controller = controller;
        InitializeComponent();
        Library.ItemsSource = _clips;
        FillChoices();
        _timer.Tick += (_, _) => ShowLive();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += (_, _) => WatchLevels();
        SizeChanged += (_, e) => QualityGrid.Columns = e.NewSize.Width < 600 ? 2 : 4;
    }

    private ClipsSettings Settings => _controller.Settings;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _controller.Changed += ShowState;
        _controller.ClipSaved += OnClipSaved;
        FillTargets();
        ShowState();
        RefreshLibrary();
        WatchLevels();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _controller.Changed -= ShowState;
        _controller.ClipSaved -= OnClipSaved;
        _timer.Stop();
        _pictures.Cancel();
    }

    /// <summary>The meters move 15 times a second, which is wasted work behind the player or with the window closed.</summary>
    private void WatchLevels() => _timer.IsEnabled = IsLoaded && IsVisible;

    // ---- Filling the controls ----

    private void FillChoices()
    {
        _filling = true;
        Fill(ReplayLength, Settings.ReplaySeconds, ("5 sec", 5), ("10 sec", 10), ("15 sec", 15), ("30 sec", 30), ("1 min", 60), ("2 min", 120), ("5 min", 300), ("10 min", 600), ("20 min", 1200), ("Custom", CustomChoice));
        if (Chosen(ReplayLength, 0) != Settings.ReplaySeconds) ReplayLength.SelectedIndex = ReplayLength.Items.Count - 1;
        ShowCustom();
        Fill(Size, Settings.MaxHeight, ("Original", 0), ("1440p", 1440), ("1080p", 1080), ("720p", 720));
        Fill(Fps, Settings.Fps, ("30", 30), ("60", 60), ("120", 120));
        Fill(Quality, Settings.Quality, ("Good", ClipQuality.Good), ("High", ClipQuality.High), ("Best", ClipQuality.Best));
        Fill(Codec, Settings.Codec, ("H.264", VideoCodec.H264), ("HEVC", VideoCodec.Hevc), ("AV1", VideoCodec.Av1));
        Fill(Computer, Settings.Computer, ("Everything I hear", ComputerSound.Everything), ("Only the recorded window", ComputerSound.OnlyThisWindow), ("Off", ComputerSound.Off));
        FillMicrophones(false);
        Separate.IsChecked = Settings.SeparateTracks;
        Pointer.IsChecked = Settings.Cursor;
        Notices.IsChecked = Settings.ShowNotices;
        ComputerVolume.Value = Settings.ComputerVolume * 100;
        MicrophoneVolume.Value = Settings.MicrophoneVolume * 100;
        _filling = false;
        ShowVolumes();
    }

    private static void Fill<T>(ComboBox box, T chosen, params (string Name, T Value)[] choices)
    {
        var items = choices.Select(choice => new Choice<T>(choice.Name, choice.Value)).ToArray();
        box.ItemsSource = items;
        box.SelectedItem = items.FirstOrDefault(item => EqualityComparer<T>.Default.Equals(item.Value, chosen)) ?? items[0];
    }

    private static T Chosen<T>(ComboBox box, T otherwise) => box.SelectedItem is Choice<T> choice ? choice.Value : otherwise;

    private void FillMicrophones(bool all)
    {
        var filling = _filling;
        _filling = true;
        List<SoundDevice> items = [new("off", "Off"), new("", "Windows default")];
        try { if (all || Settings.MicrophoneId is not null) items.AddRange(Wasapi.Microphones()); }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidCastException) { _controller.Log("Could not list microphones", error); }
        Microphone.ItemsSource = items;
        var wanted = !Settings.Microphone ? "off" : Settings.MicrophoneId ?? "";
        Microphone.SelectedItem = items.Find(item => item.Id == wanted) ?? items[Settings.Microphone ? 1 : 0];
        _filling = filling;
    }

    private void OnMicrophonesOpened(object sender, EventArgs e) => FillMicrophones(true);

    private void OnTargetsOpened(object sender, EventArgs e) => FillTargets();

    private void FillTargets()
    {
        _filling = true;
        var targets = CaptureTarget.All();
        var view = new ListCollectionView(targets);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CaptureTarget.Kind)));
        Targets.ItemsSource = view;
        var screens = targets.Where(target => target.IsScreen).ToList();
        Targets.SelectedItem = _controller.Target is { } current
            ? targets.Find(target => target.Handle == current.Handle)
            : screens.Count > 0 ? screens[Math.Clamp(Settings.Screen, 0, screens.Count - 1)] : null;
        _filling = false;
    }

    // ---- Showing what is going on ----

    private void ShowState()
    {
        var (recording, replay, busy) = (_controller.IsRecording, _controller.IsReplayOn, _controller.IsBusy);
        RecordButton.Content = recording ? "Stop and save" : "Start recording";
        RecordButton.IsEnabled = !busy;
        ReplayButton.Content = $"Clip the last {ClipMath.Length(Settings.ReplaySeconds)}";
        ReplayButton.IsEnabled = replay && !busy;
        ReplaySwitch.IsChecked = replay || _controller.IsReplayWaiting;
        ReplaySwitch.IsEnabled = !busy && !recording;
        // These are fixed once a clip has begun.
        Targets.IsEnabled = SoundGrid.IsEnabled = QualityGrid.IsEnabled = Separate.IsEnabled = Pointer.IsEnabled = VolumeGrid.IsEnabled = !recording && !busy;

        ShowProblem(_controller.Problem);
        ShowKeys();
        Folder.Text = Settings.Folder;
        ShowSizes();
        ShowLive();
    }

    public void ShowProblem(string? text)
    {
        ProblemText.Text = text ?? "";
        ProblemBar.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowLive()
    {
        ComputerMeter.Value = Level(_controller.ComputerPeak);
        MicrophoneMeter.Value = Level(_controller.MicrophonePeak);
        var by = _controller.EncoderLabel is { Length: > 0 } label ? $" Encoding on {(label == "processor" ? "the processor, which slows games down" : label)}." : "";
        var sound = _controller.RecordsEverythingInstead ? " Only this window's sound isn't available, so everything is recorded."
            : Settings.Computer == ComputerSound.OnlyThisWindow && (_controller.Target ?? Targets.SelectedItem as CaptureTarget) is { IsScreen: true } ? " A whole screen is chosen, so all sound is recorded." : "";
        Status.Text = _controller switch
        {
            { IsBusy: true } => "One moment…",
            { IsRecording: true } => $"Recording {ClipMath.Clock(_controller.RecordingFor.TotalSeconds)}.{by}{sound}",
            { IsReplayOn: true } => $"Clipping is on.{Shortcut(Settings.ReplayKey, _controller.ReplayKeyProblem, $" saves the last {ClipMath.Length(Settings.ReplaySeconds)}.")}{by}{sound}",
            { IsReplayWaiting: true } => "Clipping isn't running right now. It keeps trying by itself.",
            _ => $"Ready.{Shortcut(Settings.RecordKey, _controller.RecordKeyProblem, " starts and stops from inside a game.")}{sound}",
        };
        static string Shortcut(string key, string? problem, string does) => problem is null && key.Length > 0 ? $" {key}{does}" : "";
    }

    /// <summary>Loudness as ears judge it: the bottom of the meter is 50 dB below full.</summary>
    private static double Level(float peak) => peak <= 0.003f ? 0 : Math.Clamp(1 + Math.Log10(peak) / 2.5, 0, 1);

    private void ShowSizes()
    {
        var target = _controller.Target ?? Targets.SelectedItem as CaptureTarget;
        if (target is null) return;
        var (width, height) = ClipMath.Scale(target.Width, target.Height, Settings.MaxHeight);
        var perMinute = ClipMath.BitRate(width, height, Settings.Fps, Settings.Quality, Settings.Codec) / 8 * 60;
        var kept = perMinute * Settings.ReplaySeconds / 60;
        var hint = $"{width} × {height}. About {ClipMath.Bytes(perMinute)} a minute. Clipping keeps about {ClipMath.Bytes(kept)} {(kept < PacketStore.UsualMemory ? "in memory" : "in memory and temporary files")}.";
        if (Settings.Codec != VideoCodec.H264) hint += Settings.Codec == VideoCodec.Av1
            ? " AV1 needs a recent graphics card, and older phones can't play it."
            : " Some browsers and chat apps can't play HEVC.";
        SizeHint.Text = hint;
    }

    private void ShowVolumes()
    {
        ComputerVolumeText.Text = $"Computer volume in the clip: {ComputerVolume.Value:0}%";
        MicrophoneVolumeText.Text = $"Microphone volume in the clip: {MicrophoneVolume.Value:0}%";
    }

    // ---- Recording ----

    private async void OnRecord(object sender, RoutedEventArgs e) => await _controller.ToggleRecording();
    private async void OnSaveReplay(object sender, RoutedEventArgs e) => await _controller.SaveReplay();
    private async void OnReplaySwitch(object sender, RoutedEventArgs e) => await _controller.SetReplay(ReplaySwitch.IsChecked == true);

    private async void OnTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && Targets.SelectedItem is CaptureTarget target) await _controller.SelectTarget(target);
    }

    private void OnReplayLength(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        var seconds = Chosen(ReplayLength, 30);
        ShowCustom();
        if (seconds != CustomChoice) { _controller.SetReplayLength(seconds); return; }
        CustomSeconds.Focus();
        CustomSeconds.SelectAll();
    }

    private void ShowCustom()
    {
        CustomSeconds.Text = Settings.ReplaySeconds.ToString();
        CustomLength.Visibility = Chosen(ReplayLength, 0) == CustomChoice ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCustomText(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    private void OnCustomKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OnCustomDone(sender, e);
    }

    private void OnCustomDone(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(CustomSeconds.Text, out var seconds)) _controller.SetReplayLength(seconds);
        CustomSeconds.Text = Settings.ReplaySeconds.ToString();
    }

    private async void OnCaptureSetting(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        Settings.MaxHeight = Chosen(Size, 0);
        Settings.Fps = Chosen(Fps, 60);
        Settings.Quality = Chosen(Quality, ClipQuality.High);
        Settings.Codec = Chosen(Codec, VideoCodec.H264);
        Settings.Computer = Chosen(Computer, ComputerSound.Everything);
        if (Microphone.SelectedItem is SoundDevice microphone)
        {
            Settings.Microphone = microphone.Id != "off";
            Settings.MicrophoneId = microphone.Id is "off" or "" ? null : microphone.Id;
        }
        Settings.SeparateTracks = Separate.IsChecked == true;
        Settings.Cursor = Pointer.IsChecked == true;
        await _controller.ApplyCaptureSettings();
    }

    private void OnPlainSetting(object sender, RoutedEventArgs e)
    {
        Settings.ShowNotices = Notices.IsChecked == true;
        _controller.Save();
    }

    private void OnVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_filling) return;
        Settings.ComputerVolume = ComputerVolume.Value / 100;
        Settings.MicrophoneVolume = MicrophoneVolume.Value / 100;
        ShowVolumes();
        _controller.ApplyVolumes();
    }

    private void ShowKeys()
    {
        RecordKey.Text = Shown(RecordKey, Settings.RecordKey);
        ReplayKey.Text = Shown(ReplayKey, Settings.ReplayKey);
        const string help = "To change the hotkey, click its box and press the new keys. Backspace removes it.";
        RecordKeyHint.Text = _controller.RecordKeyProblem ?? help;
        ReplayKeyHint.Text = _controller.ReplayKeyProblem ?? help;
        static string Shown(TextBox box, string key) => key.Length > 0 ? key : box.IsKeyboardFocused ? "Press the keys" : "None";
    }

    private void OnShortcutFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowKeys();

    /// <summary>Takes the keys that are pressed, so nobody has to know how to spell a shortcut.</summary>
    private void OnShortcutKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift) return;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var text = "";
        if (key is not (Key.Back or Key.Delete) || Keyboard.Modifiers != ModifierKeys.None)
        {
            var modifiers = Core.HotkeyModifiers.None;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= Core.HotkeyModifiers.Ctrl;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= Core.HotkeyModifiers.Alt;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= Core.HotkeyModifiers.Shift;
            text = new Core.Hotkey(modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString();
            if (!Core.Hotkey.TryParse(text, out _))
            {
                (sender == RecordKey ? RecordKeyHint : ReplayKeyHint).Text = "Use an F-key, or hold Ctrl or Alt with another key.";
                return;
            }
        }
        if (sender == RecordKey) Settings.RecordKey = text; else Settings.ReplayKey = text;
        _controller.Save();
        _controller.RegisterKeys();
    }

    private void OnFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Where to save clips", InitialDirectory = Directory.Exists(Settings.Folder) ? Settings.Folder : null };
        if (dialog.ShowDialog() != true) return;
        Settings.Folder = dialog.FolderName;
        _controller.Save();
        ShowState();
        RefreshLibrary();
    }

    // ---- Library ----

    private void OnClipSaved(string path) => RefreshLibrary();

    public async void RefreshLibrary()
    {
        _pictures.Cancel();
        _pictures = new CancellationTokenSource();
        var cancel = _pictures.Token;
        var (folder, recording) = (Settings.Folder, _controller.RecordingPath);
        var known = _clips.ToDictionary(clip => clip.Path, StringComparer.OrdinalIgnoreCase);
        List<ClipItem> found;
        try
        {
            found = await Task.Run(() => !Directory.Exists(folder) ? [] : new DirectoryInfo(folder).EnumerateFiles()
                .Where(file => !file.Name.StartsWith('.') && file.FullName != recording && ClipItem.Extensions.Contains(file.Extension.ToLowerInvariant()))
                .OrderByDescending(file => file.LastWriteTimeUtc).Take(MostClips)
                .Select(file => known.TryGetValue(file.FullName, out var old) && old.Size == file.Length && old.Changed == file.LastWriteTime ? old : new ClipItem(file))
                .ToList(), cancel);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested) return;
        var selected = (Library.SelectedItem as ClipItem)?.Path;
        _clips.Clear();
        foreach (var clip in found) _clips.Add(clip);
        Library.SelectedItem = found.Find(clip => clip.Path == selected);
        Empty.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LibraryHint.Visibility = found.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (found.Count == 0) return;
        try { await Task.Run(() => Ffmpeg.Load(), CancellationToken.None); }
        catch (MediaException error)
        {
            _controller.Log(error.Message);
            ShowProblem(error.Message);
            return;
        }
        await Task.Run(() =>
        {
            foreach (var clip in found.Where(clip => clip.Picture is null))
            {
                if (cancel.IsCancellationRequested) return;
                clip.LoadPicture();
            }
        }, CancellationToken.None);
    }

    private ClipItem? Selected => Library.SelectedItem as ClipItem;

    private void OnClipDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && (e.OriginalSource as FrameworkElement)?.DataContext is ClipItem clip) OpenRequested?.Invoke(clip.Path);
    }

    private void OnClipKey(object sender, KeyEventArgs e)
    {
        if (Selected is not { } clip) return;
        if (e.Key == Key.Enter) OpenRequested?.Invoke(clip.Path);
        else if (e.Key == Key.Delete) Delete(clip);
        else if (e.Key == Key.F2) Rename(clip);
        else return;
        e.Handled = true;
    }

    /// <summary>The list has no scrollbar of its own, so the page scrolls.</summary>
    private void OnLibraryWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - e.Delta * 0.6);
    }

    private void OnClipMenu(object sender, RoutedEventArgs e)
    {
        foreach (var item in ((ContextMenu)sender).Items.OfType<MenuItem>()) item.IsEnabled = Selected is not null;
    }

    private void OnClipPlay(object sender, RoutedEventArgs e) { if (Selected is { } clip) OpenRequested?.Invoke(clip.Path); }

    private void OnClipSend(object sender, RoutedEventArgs e) { if (Selected is { } clip) SendRequested?.Invoke(clip.Path); }

    private void OnClipCopy(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } clip) return;
        try { Clipboard.SetFileDropList([clip.Path]); }
        catch (System.Runtime.InteropServices.COMException) { ShowProblem("Another app is using the clipboard. Try again."); }
    }

    private void OnClipShow(object sender, RoutedEventArgs e) { if (Selected is { } clip) ShowInFolder(clip.Path); }
    private void OnClipRename(object sender, RoutedEventArgs e) { if (Selected is { } clip) Rename(clip); }
    private void OnClipDelete(object sender, RoutedEventArgs e) { if (Selected is { } clip) Delete(clip); }

    public static void ShowInFolder(string path) => Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();

    private void Rename(ClipItem clip)
    {
        if (RenameWindow.Ask(Window.GetWindow(this), clip.Name) is not { } name) return;
        var target = Path.Combine(Path.GetDirectoryName(clip.Path)!, ClipMath.CleanName(name, clip.Name) + Path.GetExtension(clip.Path));
        if (target.Equals(clip.Path, StringComparison.Ordinal)) return;
        try
        {
            if (File.Exists(target) && !target.Equals(clip.Path, StringComparison.OrdinalIgnoreCase)) throw new IOException("There is already a clip with that name.");
            File.Move(clip.Path, target);
            ShowProblem(null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ShowProblem($"Could not rename it. {error.Message}"); }
        RefreshLibrary();
    }

    private void Delete(ClipItem clip)
    {
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(clip.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException) { ShowProblem($"Could not delete it. {error.Message}"); }
        RefreshLibrary();
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            Process.Start(new ProcessStartInfo(Settings.Folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { ShowProblem($"Could not open the folder. {error.Message}"); }
    }

    private void OnPlayFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Play a video or sound file",
            Filter = "Video and sound|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.m4v;*.wmv;*.flv;*.ts;*.m2ts;*.mts;*.mpg;*.mpeg;*.vob;*.3gp;*.ogv;*.gif;*.mp3;*.m4a;*.aac;*.flac;*.wav;*.ogg;*.opus;*.wma|All files|*.*",
        };
        if (dialog.ShowDialog() == true) OpenRequested?.Invoke(dialog.FileName);
    }
}
