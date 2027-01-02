using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Essentials.Tools.Screenshots;

public partial class ScreenshotsView : UserControl
{
    private const int RecentCount = 12, ThumbnailWidth = 150, ThumbnailHeight = 96;

    private static readonly (CaptureKind Kind, string Name)[] Shortcuts =
        [(CaptureKind.Area, "Area or window"), (CaptureKind.Screen, "Full screen"), (CaptureKind.Window, "Active window"), (CaptureKind.Text, "Copy text")];

    private readonly ScreenshotsTool _tool;
    private readonly List<(CaptureKind Kind, HotkeyBox Box, TextBlock Problem)> _keys = [];
    private readonly bool _ready;
    private int _recentRun;

    public ScreenshotsView(ScreenshotsTool tool)
    {
        InitializeComponent();
        _tool = tool;
        foreach (var (kind, name) in Shortcuts) AddKeyRow(kind, name);
        AfterBox.SelectedIndex = (int)tool.Settings.After;
        FormatBox.SelectedIndex = (int)tool.Settings.Format;
        PointerBox.IsChecked = tool.Settings.IncludePointer;
        ParagraphBox.IsChecked = tool.Settings.TextAsParagraph;
        _ready = true;

        Loaded += (_, _) =>
        {
            tool.Changed += Refresh;
            tool.Output.Saved += OnSaved;
            Refresh();
            LoadRecent();
            LoadLanguages();
        };
        Unloaded += (_, _) =>
        {
            tool.Changed -= Refresh;
            tool.Output.Saved -= OnSaved;
        };
    }

    private void AddKeyRow(CaptureKind kind, string name)
    {
        var box = new HotkeyBox { Width = 190 };
        AutomationProperties.SetName(box, $"Shortcut for {name}");
        box.GotKeyboardFocus += (_, _) => _tool.ReleaseKeys();
        box.LostKeyboardFocus += (_, _) => _tool.RegisterKeys();
        box.HotkeyChosen += keys => _tool.SetKey(kind, keys);
        var label = new TextBlock { Text = name, Style = (Style)FindResource("RowLabel") };
        var problem = new TextBlock { Style = (Style)FindResource("KeyProblem") };
        DockPanel.SetDock(box, Dock.Right);
        var row = new DockPanel { Children = { box, label } };
        KeyRows.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 0, 8), Children = { row, problem } });
        _keys.Add((kind, box, problem));
    }

    private void Refresh()
    {
        foreach (var (kind, box, problem) in _keys)
        {
            box.Hotkey = _tool.KeyText(kind);
            problem.Visibility = _tool.TakenKeys.Contains(kind) ? Visibility.Visible : Visibility.Collapsed;
        }
        RepeatButton.IsEnabled = _tool.CanRepeat;
        FolderText.Text = _tool.Settings.FolderOrDefault;
        FolderText.ToolTip = _tool.Settings.FolderOrDefault;
    }

    // ---- Capture ----

    private int Delay => int.Parse((string)((ComboBoxItem)DelayBox.SelectedItem).Tag);

    private void Capture(CaptureKind kind)
    {
        ShowProblem(null);
        _ = _tool.CaptureAsync(kind, Delay, Window.GetWindow(this));
    }

    private void OnArea(object sender, RoutedEventArgs e) => Capture(CaptureKind.Area);
    private void OnScreen(object sender, RoutedEventArgs e) => Capture(CaptureKind.Screen);
    private void OnRepeat(object sender, RoutedEventArgs e) => Capture(CaptureKind.Repeat);

    private void OnOpenPicture(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Open a picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp|All files|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Edit(dialog.FileName);
    }

    private void OnFromClipboard(object sender, RoutedEventArgs e)
    {
        ShowProblem(null);
        try
        {
            if (ClipboardPicture() is { } picture) _tool.OpenEditor(picture);
            else ShowProblem("There is no picture on the clipboard. Copy one first.");
        }
        catch (Exception error) when (error is ExternalException or NotSupportedException or IOException or ArgumentException or OutOfMemoryException)
        {
            ShowProblem($"Could not read the copied picture: {error.Message}");
        }
    }

    private static Shot? ClipboardPicture()
    {
        var data = Clipboard.GetDataObject();
        if (data is null) return null;
        if (data.GetDataPresent("PNG") && data.GetData("PNG") is Stream png)
            return Shot.From(BitmapFrame.Create(png, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad));
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) return Shot.Load(files[0]);
        // The plain Windows format has an alpha channel that most apps leave at zero, so it has to be ignored.
        return Clipboard.GetImage() is { } image ? Shot.From(new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0)) : null;
    }

    private void Edit(string path)
    {
        ShowProblem(null);
        try { _tool.OpenEditor(Shot.Load(path)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or OverflowException or OutOfMemoryException or COMException)
        {
            ShowProblem($"Could not open {Path.GetFileName(path)}. It may be damaged, or not a picture Windows can read.");
        }
    }

    private void ShowProblem(string? text)
    {
        Problem.Text = text ?? "";
        Problem.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- Settings ----

    private void OnAfter(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _tool.Settings.After = (AfterCapture)AfterBox.SelectedIndex;
        _tool.SaveSettings();
    }

    private void OnFormat(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _tool.Settings.Format = (PictureFormat)FormatBox.SelectedIndex;
        _tool.SaveSettings();
    }

    private void OnPointer(object sender, RoutedEventArgs e)
    {
        _tool.Settings.IncludePointer = PointerBox.IsChecked == true;
        _tool.SaveSettings();
    }

    private void OnChangeFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Where to save screenshots" };
        if (Directory.Exists(_tool.Settings.FolderOrDefault)) dialog.InitialDirectory = _tool.Settings.FolderOrDefault;
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        _tool.Settings.Folder = dialog.FolderName;
        _tool.SaveSettings();
        Refresh();
        LoadRecent();
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Directory.CreateDirectory(_tool.Settings.FolderOrDefault).FullName;
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowProblem($"Could not open the folder: {error.Message}");
        }
    }

    // ---- Saved screenshots ----

    private void OnSaved(string path) => LoadRecent();

    private async void LoadRecent()
    {
        var run = ++_recentRun;
        var folder = _tool.Settings.FolderOrDefault;
        var pictures = await Task.Run(() => FindRecent(folder));
        if (run != _recentRun) return;
        Recent.Children.Clear();
        foreach (var (path, thumbnail) in pictures) Recent.Children.Add(Thumbnail(path, thumbnail));
        NoRecent.Visibility = pictures.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static List<(string Path, BitmapSource Thumbnail)> FindRecent(string folder)
    {
        var result = new List<(string, BitmapSource)>();
        try
        {
            if (!Directory.Exists(folder)) return result;
            var files = new DirectoryInfo(folder).EnumerateFiles(FileNames.Prefix + "*")
                .Where(f => f.Extension.ToLowerInvariant() is ".png" or ".jpg")
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(RecentCount);
            foreach (var file in files)
                if (LoadThumbnail(file.FullName) is { } thumbnail) result.Add((file.FullName, thumbnail));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return result;
    }

    private static BitmapSource? LoadThumbnail(string path)
    {
        try
        {
            using var file = Shot.OpenCopy(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = ThumbnailWidth * 2;
            image.StreamSource = file;
            image.EndInit();
            image.Freeze();
            return image;
        }
        // One damaged file must not hide the others.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or OverflowException or COMException) { return null; }
    }

    private Button Thumbnail(string path, BitmapSource picture)
    {
        var image = new Image { Source = picture, Width = ThumbnailWidth, Height = ThumbnailHeight, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var button = new Button
        {
            Style = (Style)FindResource("PlainButton"), Padding = new Thickness(6), Margin = new Thickness(0, 0, 10, 10),
            Content = image, ToolTip = $"{Path.GetFileName(path)}\nClick to mark up. Right-click for more.",
        };
        AutomationProperties.SetName(button, Path.GetFileName(path));
        button.Click += (_, _) => Edit(path);
        var copy = new MenuItem { Header = "Copy" };
        copy.Click += (_, _) => CopyFile(path);
        var show = new MenuItem { Header = "Show in folder" };
        show.Click += (_, _) => PictureOutput.ShowInFolder(path);
        button.ContextMenu = new ContextMenu { Items = { copy, show } };
        return button;
    }

    private void CopyFile(string path)
    {
        try { ShowProblem(_tool.Output.Copy(Shot.Load(path).Bitmap)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ShowProblem($"Could not copy {Path.GetFileName(path)}: {error.Message}");
        }
    }
}
