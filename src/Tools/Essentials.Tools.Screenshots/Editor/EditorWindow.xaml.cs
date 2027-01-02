using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Essentials.Tools.Screenshots;

public partial class EditorWindow : Window
{
    private const double ZoomStep = 1.25;

    private static readonly (EditTool Tool, Key Key, string Name, string Icon)[] Tools =
    [
        (EditTool.Select, Key.V, "Select and move", "M6 3L18 12L12.5 13L15.5 19.5L13 20.5L10.3 14L6 17.5Z"),
        (EditTool.Arrow, Key.A, "Arrow", "M5 19L19 5 M10 5H19V14"),
        (EditTool.Line, Key.L, "Line", "M5 19L19 5"),
        (EditTool.Rectangle, Key.R, "Rectangle", "M4 6H20V18H4Z"),
        (EditTool.Ellipse, Key.E, "Ellipse", "M12 5.5A8.5 6.5 0 1 1 12 18.5A8.5 6.5 0 1 1 12 5.5Z"),
        (EditTool.Pen, Key.P, "Pen", "M4 20L5 15.5L16 4.5L19.5 8L8.5 19Z M13.5 7L17 10.5"),
        (EditTool.Highlighter, Key.H, "Highlighter", "M8 14L15 4L20 7.5L13 17.5H9.5Z M9.5 17.5L8 20H4L7.5 14.5 M13 20H20"),
        (EditTool.Text, Key.T, "Text", "M5 8V5H19V8 M12 5V19 M9 19H15"),
        (EditTool.Number, Key.N, "Number", "M12 3.5A8.5 8.5 0 1 1 12 20.5A8.5 8.5 0 1 1 12 3.5Z M10 9.5L12.5 8V16"),
        (EditTool.Hide, Key.B, "Blur or hide", "M12 3.5C12 3.5 5.5 11 5.5 14.5A6.5 6.5 0 0 0 18.5 14.5C18.5 11 12 3.5 12 3.5Z"),
        (EditTool.Crop, Key.C, "Crop", "M7 2V17H22 M2 7H17V22"),
    ];

    private static readonly (string Name, string Value)[] Colours =
    [
        ("Red", "#E5352B"), ("Orange", "#F58A1F"), ("Yellow", "#FFD42E"), ("Green", "#2EAD5B"),
        ("Blue", "#1F7AE0"), ("Purple", "#8E4EC6"), ("Black", "#111111"), ("White", "#FFFFFF"),
    ];

    private readonly Shot _shot;
    private readonly ScreenshotsSettings _settings;
    private readonly PictureOutput _output;
    private readonly TextCopier _text;
    private EditorState? _kept;
    private string? _savedPath;
    private bool _fit = true, _updating, _busy, _closeWithoutAsking;
    private (Point Pointer, double X, double Y)? _pan;

    public EditorWindow(Shot shot, ScreenshotsSettings settings, PictureOutput output, TextCopier text, double unit)
    {
        InitializeComponent();
        _shot = shot;
        _settings = settings;
        _output = output;
        _text = text;

        foreach (var (tool, key, name, icon) in Tools)
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("IconButton"),
                GroupName = "Tool",
                Tag = Geometry.Parse(icon),
                ToolTip = $"{name} ({key})",
                DataContext = tool,
            };
            AutomationProperties.SetName(button, name);
            button.Checked += (_, _) => ChooseTool(tool);
            ToolButtons.Children.Add(button);
        }
        foreach (var (name, value) in Colours)
        {
            var colour = (Color)ColorConverter.ConvertFromString(value);
            var swatch = new RadioButton
            {
                Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(colour), ToolTip = name, DataContext = colour,
            };
            swatch.Click += (_, _) =>
            {
                settings.SetColour(CurrentKind, colour);
                Surface.SetColour(colour);
                Surface.TakeFocus();
            };
            ColourOptions.Children.Add(swatch);
        }

        Surface.Load(shot, unit);
        _kept = Surface.State;
        Surface.SetFilled(settings.Filled);
        Surface.SetHideStyle(settings.Hide);
        Surface.Changed += UpdateControls;
        ToolButton(settings.Tool is EditTool.Crop or EditTool.Select || !Enum.IsDefined(settings.Tool) ? EditTool.Arrow : settings.Tool).IsChecked = true;

        SizeToPicture();
        SourceInitialized += (_, _) => StyleTitleBar();
        Loaded += (_, _) => { ZoomToFit(); Surface.TakeFocus(); };
        PreviewKeyDown += OnKey;
    }

    /// <summary>True when there are marks or a crop that were neither saved nor copied.</summary>
    public bool HasUnkeptWork => Surface.State != _kept;

    // ---- Tools and options ----

    private RadioButton ToolButton(EditTool tool) => ToolButtons.Children.OfType<RadioButton>().First(b => (EditTool)b.DataContext == tool);

    private void ChooseTool(EditTool tool)
    {
        Surface.Tool = tool;
        Surface.SetColour(_settings.ColourOf(tool));
        Surface.SetSizeStep(_settings.Sizes.GetValueOrDefault(tool, DefaultSize(tool)));
        if (_fit) ZoomToFit();
        if (tool == EditTool.Hide) ExplainHiding();
        UpdateControls();
        if (IsLoaded) Surface.TakeFocus();
    }

    private static int DefaultSize(EditTool tool) => tool is EditTool.Pen or EditTool.Rectangle or EditTool.Ellipse or EditTool.Line ? 3 : 4;

    /// <summary>What the options apply to: the selected mark, or the chosen tool when nothing is selected.</summary>
    private EditTool CurrentKind => Surface.IsTyping ? EditTool.Text : Surface.Selected is { } mark ? EditorSurface.ToolOf(mark) : Surface.Tool;

    /// <summary>Shows only the options that fit.</summary>
    private void UpdateControls()
    {
        _updating = true;
        var kind = CurrentKind;
        var isBlock = Surface.HideStyle == HideStyle.Block;
        Show(ColourOptions, kind is not (EditTool.Select or EditTool.Crop or EditTool.Hide) || kind == EditTool.Hide && isBlock);
        Show(HideOptions, kind == EditTool.Hide);
        Show(FilledOption, kind is EditTool.Rectangle or EditTool.Ellipse);
        Show(SizeOptions, kind is not (EditTool.Select or EditTool.Crop) && !(kind == EditTool.Hide && isBlock));
        Show(CropOptions, kind == EditTool.Crop);

        foreach (var swatch in ColourOptions.Children.OfType<RadioButton>()) swatch.IsChecked = (Color)swatch.DataContext == Surface.Colour;
        HideOptions.SelectedIndex = (int)Surface.HideStyle;
        FilledOption.IsChecked = Surface.Filled;
        SizeLabel.Text = kind == EditTool.Hide ? "Strength" : "Size";
        SizeSlider.Value = Surface.SizeStep;

        UndoButton.IsEnabled = Surface.CanUndo;
        RedoButton.IsEnabled = Surface.CanRedo;
        var view = Surface.Tool == EditTool.Crop ? Surface.CropDraft : Surface.State.Crop;
        CropSize.Text = PictureSize.Text = $"{view.Width} x {view.Height}";
        ZoomText.Text = $"{Surface.Zoom:P0}";
        _updating = false;

        static void Show(UIElement element, bool show) => element.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHideStyle(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || HideOptions.SelectedIndex < 0) return;
        Surface.SetHideStyle((HideStyle)HideOptions.SelectedIndex);
        ExplainHiding();
        UpdateControls();
    }

    private void OnHideListClosed(object? sender, EventArgs e) => Surface.TakeFocus();

    private void ExplainHiding() => ShowMessage(Surface.HideStyle == HideStyle.Block
        ? "A solid block removes everything under it."
        : "Blurred text can sometimes be worked out. Hide secrets with a solid block.");

    private void OnFilled(object sender, RoutedEventArgs e) => Surface.SetFilled(FilledOption.IsChecked == true);

    private void OnSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        var step = (int)Math.Round(e.NewValue);
        _settings.Sizes[CurrentKind] = step;
        Surface.SetSizeStep(step);
    }

    private void OnSizeDone(object sender, RoutedEventArgs e)
    {
        Surface.EndStep();
        Surface.TakeFocus();
    }

    private void OnUndo(object sender, RoutedEventArgs e) { Surface.FinishText(); Surface.Undo(); AfterCropChange(); }

    private void OnRedo(object sender, RoutedEventArgs e) { Surface.Redo(); AfterCropChange(); }

    private void OnApplyCrop(object sender, RoutedEventArgs e)
    {
        Surface.ApplyCrop();
        LeaveCrop();
    }

    private void OnResetCrop(object sender, RoutedEventArgs e) => Surface.ResetCrop();

    private void OnCancelCrop(object sender, RoutedEventArgs e) => LeaveCrop();

    private void LeaveCrop() => ToolButton(EditTool.Select).IsChecked = true;

    private void AfterCropChange()
    {
        if (_fit) ZoomToFit();
    }

    // ---- Keyboard ----

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
        e.Handled = true;

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.C: OnCopy(this, e); return;
                case Key.T: OnCopyText(this, e); return;
                case Key.S when shift: OnSaveAs(this, e); return;
                case Key.S: OnSave(this, e); return;
                case Key.Z when shift: OnRedo(this, e); return;
                case Key.Z: OnUndo(this, e); return;
                case Key.Y: OnRedo(this, e); return;
                case Key.OemPlus or Key.Add: OnZoomIn(this, e); return;
                case Key.OemMinus or Key.Subtract: OnZoomOut(this, e); return;
                case Key.D0 or Key.NumPad0: OnFit(this, e); return;
                case Key.D1 or Key.NumPad1: OnActualSize(this, e); return;
                case Key.W: Close(); return;
            }
            e.Handled = false;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape: OnEscape(); return;
            case Key.Enter when Surface.Tool == EditTool.Crop && e.OriginalSource is not Button: OnApplyCrop(this, e); return;
            case Key.Delete or Key.Back: Surface.DeleteSelected(); return;
        }
        // Arrow keys move the mark, unless a slider, list or button has the focus and needs them.
        var step = shift ? 10 : 1;
        Vector? move = e.Key switch
        {
            Key.Left => new(-step, 0), Key.Right => new(step, 0), Key.Up => new(0, -step), Key.Down => new(0, step), _ => null,
        };
        if (move is { } by && Surface.IsKeyboardFocused && Surface.Selected is not null)
        {
            Surface.NudgeSelected(by);
            return;
        }
        foreach (var (tool, key, _, _) in Tools)
        {
            if (key != e.Key || shift || e.OriginalSource is ComboBox or ComboBoxItem) continue;
            ToolButton(tool).IsChecked = true;
            return;
        }
        e.Handled = false;
    }

    /// <summary>Esc backs out one step at a time and never closes the window, so work is not lost by accident.</summary>
    private void OnEscape()
    {
        if (Surface.CancelDrag()) return;
        if (Surface.Tool == EditTool.Crop || Surface.Selected is null) LeaveCrop();
        else Surface.ClearSelection();
    }

    // ---- Zoom and pan ----

    private void SizeToPicture()
    {
        var area = SystemParameters.WorkArea;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Width = Math.Clamp(_shot.Width / dpi + 130, MinWidth, Math.Max(MinWidth, area.Width * 0.9));
        Height = Math.Clamp(_shot.Height / dpi + 220, MinHeight, Math.Max(MinHeight, area.Height * 0.9));
    }

    private void ZoomToFit()
    {
        _fit = true;
        if (Scroller.ActualWidth <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var room = Surface.Margin.Left * 2 + 2;
        var view = Surface.View;
        // Small pictures stay at real size. Enlarging them would only make them look worse.
        Surface.SetZoom(Math.Min(1, dpi * Math.Min((Scroller.ActualWidth - room) / view.Width, (Scroller.ActualHeight - room) / view.Height)));
    }

    /// <summary>Zooms so that the same picture point stays under the pointer, or in the middle.</summary>
    private void ZoomBy(double factor, Point? around = null)
    {
        _fit = false;
        var fixedPoint = around ?? new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2);
        var inPicture = Surface.ToPicture(Scroller.TranslatePoint(fixedPoint, Surface));
        Surface.SetZoom(Surface.Zoom * factor);
        Scroller.UpdateLayout();
        var now = Surface.TranslatePoint(Surface.FromPicture(inPicture), Scroller);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + now.X - fixedPoint.X);
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + now.Y - fixedPoint.Y);
    }

    private void OnScrollerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_fit && IsLoaded) ZoomToFit();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) ZoomBy(Math.Pow(ZoomStep, e.Delta / 120.0), e.GetPosition(Scroller));
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - e.Delta);
        else return;
        e.Handled = true;
    }

    private void OnPanStart(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        _pan = (e.GetPosition(Scroller), Scroller.HorizontalOffset, Scroller.VerticalOffset);
        Scroller.CaptureMouse();
        e.Handled = true;
    }

    private void OnPanMove(object sender, MouseEventArgs e)
    {
        if (_pan is not { } pan) return;
        var by = e.GetPosition(Scroller) - pan.Pointer;
        Scroller.ScrollToHorizontalOffset(pan.X - by.X);
        Scroller.ScrollToVerticalOffset(pan.Y - by.Y);
    }

    private void OnPanEnd(object sender, MouseButtonEventArgs e)
    {
        if (_pan is null || e.ChangedButton != MouseButton.Middle) return;
        _pan = null;
        Scroller.ReleaseMouseCapture();
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => ZoomBy(ZoomStep);
    private void OnZoomOut(object sender, RoutedEventArgs e) => ZoomBy(1 / ZoomStep);
    private void OnFit(object sender, RoutedEventArgs e) => ZoomToFit();
    private void OnActualSize(object sender, RoutedEventArgs e) => ZoomBy(1 / Surface.Zoom);

    // ---- Output ----

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var state = FinishedState();
        if (_output.Copy(state.Render(_shot)) is { } problem) { ShowMessage(problem); return; }
        _kept = state;
        ShowMessage("Copied. Paste it anywhere.");
    }

    private async void OnSave(object sender, RoutedEventArgs e) => await SaveAsync(_savedPath);

    private async void OnSaveAs(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var suggested = _savedPath ?? _output.NextPath();
        var dialog = new SaveFileDialog
        {
            Title = "Save screenshot",
            Filter = "PNG picture (sharp, best for screenshots)|*.png|JPEG picture (smaller file)|*.jpg",
            FilterIndex = Path.GetExtension(suggested).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ? 2 : 1,
            FileName = Path.GetFileName(suggested),
        };
        // The dialog falls back to its own choice when the folder does not exist yet.
        if (Path.GetDirectoryName(suggested) is { } folder && Directory.Exists(folder)) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(this) == true) await SaveAsync(dialog.FileName);
    }

    /// <summary>Saves to a path, or to a new file in the screenshots folder when there is none yet.</summary>
    private async Task SaveAsync(string? path)
    {
        if (_busy) return;
        _busy = true;
        SaveButton.IsEnabled = SaveAsButton.IsEnabled = false;
        try
        {
            var state = FinishedState();
            _savedPath = await _output.SaveAsync(state.Render(_shot), path);
            _kept = state;
            ShowMessage($"Saved as {Path.GetFileName(_savedPath)}", canShowFile: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            ShowMessage($"Could not save: {error.Message}");
        }
        finally
        {
            _busy = false;
            SaveButton.IsEnabled = SaveAsButton.IsEnabled = true;
        }
    }

    /// <summary>Includes text that is still being typed, and a crop that was drawn but not applied yet.</summary>
    private EditorState FinishedState()
    {
        Surface.FinishText();
        if (Surface.Tool == EditTool.Crop) OnApplyCrop(this, new RoutedEventArgs());
        return Surface.State;
    }

    private void OnShowFile(object sender, RoutedEventArgs e)
    {
        if (_savedPath is not null) PictureOutput.ShowInFolder(_savedPath);
    }

    private void ShowMessage(string text, bool canShowFile = false)
    {
        Message.Text = text;
        Message.ToolTip = text;
        ShowFileButton.Visibility = canShowFile ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- Closing ----

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        Surface.FinishText();
        if (!_closeWithoutAsking && HasUnkeptWork
            && MessageBox.Show(this, "You changed this picture but have not saved or copied it. Close it anyway?",
                "Close screenshot", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        _settings.Tool = Surface.Tool;
        _settings.Filled = Surface.Filled;
        _settings.Hide = Surface.HideStyle;
    }

    /// <summary>Used when the app exits: unkept work goes to the screenshots folder instead of being lost.</summary>
    public void CloseForExit()
    {
        Surface.FinishText();
        if (HasUnkeptWork) _output.Save(Surface.State.Render(_shot), null);
        _closeWithoutAsking = true;
        Close();
    }

    /// <summary>Matches the title bar to the theme, as the app does for its own window.</summary>
    private void StyleTitleBar()
    {
        if (TryFindResource("BackBrush") is not SolidColorBrush { Color: var back }) return;
        var handle = new WindowInteropHelper(this).Handle;
        var dark = Annotation.Contrast(back) == Colors.White ? 1 : 0;
        var caption = back.R | back.G << 8 | back.B << 16;
        _ = Native.DwmSetNumber(handle, Native.DarkTitleBar, ref dark, 4);
        _ = Native.DwmSetNumber(handle, Native.CaptionColour, ref caption, 4);
    }
}
