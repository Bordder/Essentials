using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Essentials.Tools.WindowManager.Logic;
using Essentials.Tools.WindowManager.Windows;

namespace Essentials.Tools.WindowManager.Views;

/// <summary>The tool's page. It shows and changes settings; the tool itself does the work.</summary>
public partial class WindowManagerView : UserControl
{
    private sealed record PresetCard(SizePreset Preset)
    {
        public string Name => Preset.Name;
        public string Size => $"{Preset.Width} × {Preset.Height}";
        public string Detail => Preset.Shortcut.Length > 0 ? Preset.Shortcut : Preset.ContentOnly ? "Without title bar" : "";
        public string EditLabel => $"Edit {Preset.Name}";
    }

    private sealed record ScreenChoice(string? Device, string Name);
    private sealed record ZoneKeysChoice(string Keys, string Name) { public override string ToString() => Name; }

    private const double NarrowWidth = 560;

    private readonly WindowManagerTool _tool;
    private readonly ObservableCollection<WindowRow> _windows = [];
    private readonly Dictionary<WindowAction, (ShortcutBox Box, TextBlock Problem)> _actions = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IReadOnlyList<Screen> _screens = [];
    private SizePreset? _editing;
    private bool _filling; // True while code, not the person, sets the controls.

    internal WindowManagerView(WindowManagerTool tool)
    {
        _tool = tool;
        InitializeComponent();
        WindowList.ItemsSource = _windows;
        _timer.Tick += (_, _) => { if (IsVisible) { RefreshWindows(); RefreshScreens(); } };

        Map.SelectionChanged += ShowZoneButtons;
        Map.Edited += LayoutEdited;
        Map.ZoneChosen += () => OnToZoneClick(this, new RoutedEventArgs());
        // The map keeps the shape of the screen, up to a height that leaves room for the buttons.
        SizeChanged += (_, _) => Arrange(ActualWidth < NarrowWidth);
        Tabs.SizeChanged += (_, _) => ShapeMap();

        BuildShortcuts();
        SetUpShortcutBox(PresetShortcut);
        ShowPresets();
        ShowArrangements();
        DragWithShift.IsChecked = Settings.DragWithShift;

        Loaded += (_, _) =>
        {
            _tool.Said -= Say;
            _tool.Said += Say;
            _tool.ArrangementsChanged -= ShowArrangements;
            _tool.ArrangementsChanged += ShowArrangements;
            ShowArrangements();
            RefreshScreens();
            RefreshWindows();
            ShowLayouts();
            ShowShortcutProblems();
            _timer.Start();
        };
        Unloaded += (_, _) =>
        {
            _timer.Stop();
            _tool.Said -= Say;
            _tool.ArrangementsChanged -= ShowArrangements;
        };
    }

    private WindowSettings Settings => _tool.Settings;
    private WindowRow? Target => WindowList.SelectedItem as WindowRow;
    private string? ChosenScreen => (ScreenBox.SelectedItem as ScreenChoice)?.Device;
    private ZoneLayout CurrentLayout => Settings.LayoutFor(ChosenScreen ?? "");

    private void Say(string message, bool problem)
    {
        Status.Text = message;
        Status.SetResourceReference(TextBlock.ForegroundProperty, problem ? "ProblemBrush" : "TextBrush");
        UndoButton.IsEnabled = _tool.CanUndo;
        RefreshWindows();
    }

    private async void OnUndoClick(object sender, RoutedEventArgs e)
    {
        await _tool.UndoAsync();
        FillSize();
    }

    private bool HasTarget()
    {
        if (Target is not null) return true;
        Say("Choose a window from the list first.", true);
        return false;
    }

    private void Arrange(bool narrow)
    {
        Grid.SetRowSpan(WindowPanel, narrow ? 1 : 2);
        Grid.SetColumnSpan(WindowPanel, narrow ? 3 : 1);
        WindowPanel.MaxHeight = narrow ? 142 : double.PositiveInfinity;
        Grid.SetRow(Tabs, narrow ? 1 : 0);
        Grid.SetRowSpan(Tabs, narrow ? 1 : 2);
        Grid.SetColumn(Tabs, narrow ? 0 : 2);
        Grid.SetColumnSpan(Tabs, narrow ? 3 : 1);
    }

    // ---- Open windows ----

    private void RefreshWindows()
    {
        var open = Desktop.Windows();
        for (var i = _windows.Count - 1; i >= 0; i--)
            if (!open.Contains(_windows[i].Handle)) _windows.RemoveAt(i);
        foreach (var row in _windows) row.Refresh();
        foreach (var window in open)
        {
            if (_windows.Any(r => r.Handle == window)) continue;
            // Sorted by app, because front-to-back order would shuffle the list all the time.
            var row = new WindowRow(window);
            var index = 0;
            while (index < _windows.Count && string.Compare(_windows[index].App, row.App, StringComparison.CurrentCultureIgnoreCase) <= 0) index++;
            _windows.Insert(index, row);
        }
        if (Target is null)
            WindowList.SelectedItem = open.Select(w => _windows.First(r => r.Handle == w)).FirstOrDefault(r => !r.IsOurs) ?? _windows.FirstOrDefault();
        NoWindows.Visibility = _windows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.IsEnabled = _tool.CanUndo;
    }

    private void OnWindowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource == WindowList) FillSize();
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        var row = (WindowRow)((FrameworkElement)sender).DataContext;
        WindowList.SelectedItem = row;
        _tool.TogglePin(row.Handle);
        // Windows does this a moment later, because it asks the other program.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, async () => { await Task.Delay(80); row.Refresh(); });
    }

    // ---- Size ----

    private void FillSize()
    {
        if (Target is not { } target || Native.IsIconic(target.Handle) || Desktop.Metrics(target.Handle) is not { } now) return;
        var (width, height) = ContentOnly.IsChecked == true ? (now.ContentWidth, now.ContentHeight) : (now.Visible.Width, now.Visible.Height);
        WidthBox.Text = width.ToString(CultureInfo.InvariantCulture);
        HeightBox.Text = height.ToString(CultureInfo.InvariantCulture);
        if (Desktop.ScreenOf(target.Handle) is not { } screen) return;
        LeftBox.Text = (now.Visible.X - screen.Area.X).ToString(CultureInfo.InvariantCulture);
        TopBox.Text = (now.Visible.Y - screen.Area.Y).ToString(CultureInfo.InvariantCulture);
    }

    private void OnContentOnlyClick(object sender, RoutedEventArgs e) => FillSize();

    private void OnPositionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TopPanel is null) return; // Still being built.
        LeftPanel.Visibility = TopPanel.Visibility = PositionBox.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSizeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnApplyClick(sender, e);
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (!HasTarget() || ReadSize(WidthBox, HeightBox) is not { } size) return;
        var window = Target!.Handle;
        var anchor = Anchor.Keep;
        if (PositionBox.SelectedIndex == 1) anchor = Anchor.Centre;
        else if (PositionBox.SelectedIndex == 2)
        {
            if (!TryReadOffset(LeftBox, out var left) || !TryReadOffset(TopBox, out var top))
            {
                Say("The position has to be a whole number of pixels.", true);
                return;
            }
            var origin = Desktop.ScreenOf(window)?.Area ?? default;
            anchor = Anchor.At(origin.X + left, origin.Y + top);
        }
        await _tool.ResizeAsync(window, size.Width, size.Height, ContentOnly.IsChecked == true, anchor);
        FillSize();
    }

    private (int Width, int Height)? ReadSize(TextBox width, TextBox height)
    {
        if (SizePreset.ParseLength(width.Text) is { } w && SizePreset.ParseLength(height.Text) is { } h) return (w, h);
        Say($"Width and height have to be whole numbers from {SizePreset.MinLength} to {SizePreset.MaxLength}.", true);
        return null;
    }

    private static bool TryReadOffset(TextBox box, out int value) =>
        int.TryParse(box.Text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) && Math.Abs(value) <= SizePreset.MaxLength;

    // ---- Presets ----

    private void ShowPresets()
    {
        PresetList.ItemsSource = Settings.Presets.Select(p => new PresetCard(p)).ToArray();
        PresetHint.Text = Settings.Presets.Count == 0
            ? "No presets yet. Type a size above and choose Save as preset."
            : "Click one to resize the selected window.";
    }

    private async void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (!HasTarget()) return;
        var preset = ((PresetCard)((FrameworkElement)sender).DataContext).Preset;
        await _tool.ResizeAsync(Target!.Handle, preset.Width, preset.Height, preset.ContentOnly,
            PositionBox.SelectedIndex == 1 ? Anchor.Centre : Anchor.Keep);
        FillSize();
    }

    private void OnSavePresetClick(object sender, RoutedEventArgs e)
    {
        if (ReadSize(WidthBox, HeightBox) is { } size)
            EditPreset(new SizePreset { Name = $"{size.Width} × {size.Height}", Width = size.Width, Height = size.Height, ContentOnly = ContentOnly.IsChecked == true });
    }

    private void OnEditPresetClick(object sender, RoutedEventArgs e) => EditPreset(((PresetCard)((FrameworkElement)sender).DataContext).Preset);

    private void EditPreset(SizePreset preset)
    {
        _editing = preset;
        PresetName.Text = preset.Name;
        PresetWidth.Text = preset.Width.ToString(CultureInfo.InvariantCulture);
        PresetHeight.Text = preset.Height.ToString(CultureInfo.InvariantCulture);
        PresetShortcut.Shortcut = preset.Shortcut;
        PresetContentOnly.IsChecked = preset.ContentOnly;
        PresetDelete.Visibility = Settings.Presets.Contains(preset) ? Visibility.Visible : Visibility.Collapsed;
        PresetEditor.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { PresetName.Focus(); PresetName.SelectAll(); PresetEditor.BringIntoView(); });
    }

    private void OnPresetDoneClick(object sender, RoutedEventArgs e)
    {
        if (_editing is not { } preset || ReadSize(PresetWidth, PresetHeight) is not { } size) return;
        var shortcut = PresetShortcut.Shortcut;
        if (ShortcutPlan.UsedBy(Settings, shortcut, preset) is { } user)
        {
            Say($"{shortcut} is already used for “{user}”.", true);
            return;
        }
        var name = PresetName.Text.Trim();
        preset.Name = name.Length > 0 ? name : $"{size.Width} × {size.Height}";
        (preset.Width, preset.Height, preset.Shortcut, preset.ContentOnly) = (size.Width, size.Height, shortcut, PresetContentOnly.IsChecked == true);
        if (!Settings.Presets.Contains(preset)) Settings.Presets.Add(preset);
        _tool.Save();
        _tool.ApplyShortcuts();
        ClosePresetEditor();
        ShowPresets();
        if (_tool.IsTaken(shortcut)) Say($"Saved, but another app already uses {shortcut}. Choose other keys.", true);
        else Say($"Saved {preset.Name}.", false);
    }

    private void OnPresetDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_editing is not { } preset) return;
        Settings.Presets.Remove(preset);
        _tool.Save();
        _tool.ApplyShortcuts();
        ClosePresetEditor();
        ShowPresets();
        Say($"Deleted {preset.Name}.", false);
    }

    private void OnPresetCancelClick(object sender, RoutedEventArgs e) => ClosePresetEditor();

    private void ClosePresetEditor()
    {
        _editing = null;
        PresetEditor.Visibility = Visibility.Collapsed;
    }

    // ---- Layouts ----

    private void RefreshScreens()
    {
        var screens = Desktop.Screens();
        if (screens.SequenceEqual(_screens)) return;
        _screens = screens;
        var before = ChosenScreen;
        var choices = new List<ScreenChoice> { new(null, "Every screen") };
        choices.AddRange(screens.Select((s, i) => new ScreenChoice(s.Device, $"Screen {i + 1}, {s.Area.Width} × {s.Area.Height}{(s.IsMain ? " (main)" : "")}")));
        _filling = true;
        ScreenBox.ItemsSource = choices;
        ScreenBox.SelectedItem = choices.Find(c => c.Device == before) ?? choices[0];
        _filling = false;
        ScreenPanel.Visibility = screens.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ShowLayouts();
    }

    private void ShowLayouts()
    {
        _filling = true;
        LayoutList.ItemsSource = Settings.Layouts.ToArray();
        LayoutList.SelectedItem = CurrentLayout;
        LayoutName.Text = CurrentLayout.Name;
        GapSlider.Value = Settings.Gap;
        _filling = false;
        GapLabel.Text = $"Gap between zones: {Settings.Gap} px";
        DeleteLayoutButton.IsEnabled = Settings.Layouts.Count > 1;
        Map.Layout = CurrentLayout;
        Map.Gap = Settings.Gap;
        Map.InvalidateVisual();
        ShapeMap();
        ShowZoneButtons();
    }

    private Screen? MapScreen => _screens.FirstOrDefault(s => s.Device == ChosenScreen) ?? _screens.FirstOrDefault(s => s.IsMain) ?? _screens.FirstOrDefault();

    private void ShapeMap()
    {
        if (MapScreen is not { } screen || Tabs.ActualWidth < 60) return;
        Map.Screen = screen.WorkArea;
        var tallest = Math.Clamp(Tabs.ActualHeight * 0.42, 170, 420);
        var width = Math.Min(760, Tabs.ActualWidth - 42);
        var height = width * screen.WorkArea.Height / screen.WorkArea.Width;
        if (height > tallest) (width, height) = (width * tallest / height, tallest);
        (Map.Width, Map.Height) = (width, height);
    }

    private void ShowZoneButtons()
    {
        var root = CurrentLayout.Root;
        var zone = root.Zones()[Map.Selected];
        var room = root.Zones().Count < ZoneNode.MaxZones;
        ToZoneButton.Content = $"Move window to zone {Map.Selected + 1}";
        ColumnsButton.IsEnabled = room && zone.Width >= 2 * ZoneNode.Smallest;
        RowsButton.IsEnabled = room && zone.Height >= 2 * ZoneNode.Smallest;
        RemoveZoneButton.IsEnabled = root.Zones().Count > 1;
    }

    private void OnScreenChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling) ShowLayouts();
    }

    private void OnLayoutSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || LayoutList.SelectedItem is not ZoneLayout layout) return;
        Map.Selected = 0;
        UseLayout(layout);
    }

    private void UseLayout(ZoneLayout layout)
    {
        Settings.UseLayout(ChosenScreen, layout);
        _tool.Save();
        ShowLayouts();
    }

    private void LayoutEdited()
    {
        _tool.Save();
        ShowLayouts();
    }

    private async void OnToZoneClick(object sender, RoutedEventArgs e)
    {
        if (!HasTarget()) return;
        var window = Target!.Handle;
        var screen = ChosenScreen is null ? Desktop.ScreenOf(window) : MapScreen;
        if (screen is not null) await _tool.ToZoneAsync(window, screen, Map.Selected);
        FillSize();
    }

    private async void OnFillClick(object sender, RoutedEventArgs e)
    {
        if (MapScreen is { } screen) await _tool.FillZonesAsync(screen);
    }

    private void OnSplitColumnsClick(object sender, RoutedEventArgs e) => Split(SplitKind.Columns);
    private void OnSplitRowsClick(object sender, RoutedEventArgs e) => Split(SplitKind.Rows);

    private void Split(SplitKind kind)
    {
        if (CurrentLayout.Root.SplitZone(Map.Selected, kind, 0.5)) LayoutEdited();
    }

    private void OnRemoveZoneClick(object sender, RoutedEventArgs e)
    {
        if (!CurrentLayout.Root.RemoveZone(Map.Selected)) return;
        Map.Selected = Map.Selected;
        LayoutEdited();
    }

    private void OnLayoutNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnLayoutNameDone(sender, e);
    }

    private void OnLayoutNameDone(object sender, RoutedEventArgs e)
    {
        var name = LayoutName.Text.Trim();
        if (name == CurrentLayout.Name) return;
        if (name.Length == 0) { LayoutName.Text = CurrentLayout.Name; return; }
        CurrentLayout.Name = name;
        LayoutEdited();
    }

    private void OnGapChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_filling || GapLabel is null) return;
        Settings.Gap = (int)e.NewValue;
        _tool.Save();
        GapLabel.Text = $"Gap between zones: {Settings.Gap} px";
        Map.Gap = Settings.Gap;
        Map.InvalidateVisual();
    }

    private void OnNewLayoutClick(object sender, RoutedEventArgs e)
    {
        var layout = new ZoneLayout { Name = FreeName("My layout") };
        layout.Root.SplitZone(0, SplitKind.Columns, 0.5);
        AddLayout(layout);
    }

    private void OnDuplicateLayoutClick(object sender, RoutedEventArgs e) =>
        AddLayout(new ZoneLayout { Name = FreeName($"{CurrentLayout.Name} copy"), Root = CurrentLayout.Root.Clone() });

    private void AddLayout(ZoneLayout layout)
    {
        Settings.Layouts.Add(layout);
        Map.Selected = 0;
        UseLayout(layout);
        Say($"Added {layout.Name}. Split its zones or drag the lines to shape it.", false);
    }

    private string FreeName(string name)
    {
        var free = name;
        for (var i = 2; Settings.Layouts.Any(l => l.Name == free); i++) free = $"{name} {i}";
        return free;
    }

    private void OnDeleteLayoutClick(object sender, RoutedEventArgs e)
    {
        var layout = CurrentLayout;
        Settings.RemoveLayout(layout);
        Map.Selected = 0;
        LayoutEdited();
        Say($"Deleted {layout.Name}.", false);
    }

    private void OnDragWithShiftClick(object sender, RoutedEventArgs e)
    {
        Settings.DragWithShift = DragWithShift.IsChecked == true;
        _tool.Save();
        _tool.ApplyDragging();
    }

    /// <summary>A list inside a scrolling page would otherwise swallow the wheel.</summary>
    private void OnPassWheelOn(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        ((UIElement)((FrameworkElement)sender).Parent).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    // ---- Arrangements ----

    private void ShowArrangements() => ArrangementList.ItemsSource = Settings.Arrangements.ToArray();

    private void OnArrangementNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnCaptureClick(sender, e);
    }

    private void OnCaptureClick(object sender, RoutedEventArgs e)
    {
        var name = ArrangementName.Text.Trim();
        var arrangement = _tool.Capture(name.Length > 0 ? name : DateTime.Now.ToString("g", CultureInfo.CurrentCulture));
        if (arrangement.Windows.Count == 0)
        {
            Say("There are no open windows to save.", true);
            return;
        }
        Settings.Arrangements.Add(arrangement);
        _tool.Save();
        ArrangementName.Clear();
        ShowArrangements();
        Say($"Saved {arrangement.Name}.", false);
    }

    private async void OnRestoreClick(object sender, RoutedEventArgs e) =>
        await _tool.RestoreAsync((Arrangement)((FrameworkElement)sender).DataContext);

    private void OnDeleteArrangementClick(object sender, RoutedEventArgs e)
    {
        var arrangement = (Arrangement)((FrameworkElement)sender).DataContext;
        Settings.Arrangements.Remove(arrangement);
        _tool.Save();
        ShowArrangements();
        Say($"Deleted {arrangement.Name}.", false);
    }

    // ---- Shortcuts ----

    private void BuildShortcuts()
    {
        foreach (var action in Enum.GetValues<WindowAction>())
        {
            var label = new TextBlock { Text = ShortcutPlan.NameOf(action), Width = 190, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(StyleProperty, "BodyText");
            var box = new ShortcutBox { Width = 220, Shortcut = Settings.Shortcuts[action], Style = (Style)FindResource(typeof(TextBox)) };
            System.Windows.Automation.AutomationProperties.SetName(box, $"Shortcut: {label.Text}");
            var problem = new TextBlock { Margin = new Thickness(0, 2, 0, 0), Style = (Style)FindResource("Label") };
            problem.SetResourceReference(TextBlock.ForegroundProperty, "ProblemBrush");
            SetUpShortcutBox(box);
            box.ShortcutPressed += _ => OnActionShortcut(action);
            _actions[action] = (box, problem);
            ActionShortcuts.Children.Add(new WrapPanel { Margin = new Thickness(0, 0, 0, 4), Children = { label, box } });
            ActionShortcuts.Children.Add(problem);
        }

        var choices = new List<ZoneKeysChoice>
        {
            new(WindowSettings.DefaultZoneKeys, "Ctrl+Alt+Shift"), new("Ctrl+Alt", "Ctrl+Alt"), new("Alt+Shift", "Alt+Shift"),
            new("Ctrl+Win", "Ctrl+Win"), new("", "Off"),
        };
        if (choices.All(c => c.Keys != Settings.ZoneKeys)) choices.Insert(0, new(Settings.ZoneKeys, Settings.ZoneKeys));
        _filling = true;
        ZoneKeysBox.ItemsSource = choices;
        ZoneKeysBox.SelectedItem = choices.Find(c => c.Keys == Settings.ZoneKeys);
        _filling = false;
    }

    /// <summary>While a box is waiting for keys, the shortcuts are let go so that they reach the box.</summary>
    private void SetUpShortcutBox(ShortcutBox box)
    {
        box.RecordingChanged += _ =>
        {
            if (box.IsRecording) { _tool.PauseShortcuts(); return; }
            _tool.ApplyShortcuts();
            ShowShortcutProblems();
        };
    }

    private void OnActionShortcut(WindowAction action)
    {
        var (box, problem) = _actions[action];
        if (ShortcutPlan.UsedBy(Settings, box.Shortcut, action) is { } user)
        {
            problem.Text = $"{box.Shortcut} is already used for “{user}”.";
            problem.Visibility = Visibility.Visible;
            box.Shortcut = Settings.Shortcuts[action];
            return;
        }
        Settings.Shortcuts[action] = box.Shortcut;
        _tool.Save();
        _tool.ApplyShortcuts();
        ShowShortcutProblems();
    }

    private void OnZoneKeysChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ZoneKeysBox.SelectedItem is not ZoneKeysChoice choice) return;
        Settings.ZoneKeys = choice.Keys;
        _tool.Save();
        _tool.ApplyShortcuts();
        ShowShortcutProblems();
    }

    private void ShowShortcutProblems()
    {
        foreach (var (action, (_, problem)) in _actions)
        {
            var taken = _tool.IsTaken(Settings.Shortcuts[action]);
            problem.Text = taken ? "Another app already uses this. Choose other keys." : "";
            problem.Visibility = taken ? Visibility.Visible : Visibility.Collapsed;
        }
        var zones = Enumerable.Range(1, ZoneNode.MaxZones).Where(i => _tool.IsTaken($"{Settings.ZoneKeys}+{i}")).ToArray();
        ZoneKeysProblem.Text = zones.Length == 0 ? "" : $"Something else already uses these keys with {string.Join(", ", zones)}.";
    }
}
