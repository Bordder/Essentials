using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Essentials.Core;
using Essentials.Core.Updates;

namespace Essentials.App;

public partial class MainWindow : Window
{
    private const int WheelNotch = 120;
    private const double FadeHeight = 28;

    private static readonly DependencyProperty MenuOffsetProperty = DependencyProperty.Register(
        "MenuOffset", typeof(double), typeof(MainWindow),
        new PropertyMetadata(0d, (window, e) => ((MainWindow)window).Scroller?.ScrollToVerticalOffset((double)e.NewValue)));

    private readonly MenuModel _menu;
    private readonly AppSettings _settings;
    private readonly AppLog _log;
    private readonly UpdateModel _updates;
    private readonly BackupModel _backup;
    private readonly DispatcherTimer _revealAfterClick;
    private ToolEntry? _watched;
    private int _wheel;

    public MainWindow(MenuModel menu, SettingsModel settingsModel, AppSettings settings, AppLog log, BackupModel backup)
    {
        InitializeComponent();
        _menu = menu;
        _settings = settings;
        _log = log;
        DataContext = menu;
        SettingsPage.DataContext = settingsModel;
        BackupArea.DataContext = _backup = backup;
        UpdateButton.DataContext = _updates = settingsModel.Update;
        _revealAfterClick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(GetDoubleClickTime() + 50) };
        _revealAfterClick.Tick += (_, _) => RevealSelected();

        Width = Math.Clamp(settings.Width, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width));
        Height = Math.Clamp(settings.Height, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height));
        if (settings.Maximized) WindowState = WindowState.Maximized;

        _menu.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MenuModel.Selected)) OnToolChanged(); };
        Loaded += (_, _) => { OnToolChanged(); CentreSelected(animate: false); FocusSelectedRow(); };
        Menu.SizeChanged += (_, _) => CentreSelected(animate: false);
    }

    private ScrollViewer? Scroller => Menu.Template?.FindName("Scroller", Menu) as ScrollViewer;

    public void StoreState()
    {
        if (!IsLoaded) return;
        _settings.LastTool = _menu.Selected?.Info.Id;
        _settings.Maximized = WindowState == WindowState.Maximized;
        var bounds = WindowState == WindowState.Normal ? new Rect(0, 0, ActualWidth, ActualHeight) : RestoreBounds;
        if (bounds.IsEmpty) return;
        _settings.Width = bounds.Width;
        _settings.Height = bounds.Height;
    }

    // ---- Which page shows ----

    private void OnToolChanged()
    {
        if (_watched is not null) _watched.PropertyChanged -= OnEntryChanged;
        _watched = _menu.Selected;
        // Set by hand, because a two-way binding loses the selection when filtering rebuilds the rows.
        Menu.SelectedIndex = _watched is null ? -1 : _menu.Visible.IndexOf(_watched);
        if (_watched is not null) _watched.PropertyChanged += OnEntryChanged;
        DetailsScroller.ScrollToTop();
        ShowSettings(false);
        ShowToolPage();
    }

    private void OnEntryChanged(object? sender, PropertyChangedEventArgs e) => ShowToolPage();

    private void ShowToolPage()
    {
        var open = _menu.Selected?.IsOpen == true;
        OpenToolPage.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowSettings(bool show)
    {
        SettingsPage.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ToolPage.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        SettingsButton.Content = show ? "Back to tools" : "Settings";
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowSettings(SettingsPage.Visibility != Visibility.Visible);

    private void OnOpenClick(object sender, RoutedEventArgs e) => OpenSelected();

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void OnCloseToolClick(object sender, RoutedEventArgs e)
    {
        _menu.Selected?.Close();
        FocusSelectedRow();
    }

    /// <summary>Shows a tool that was asked for from outside the menu.</summary>
    public void OpenTool(ToolEntry entry)
    {
        _menu.Query = "";
        _menu.Selected = entry;
        // A failure message is on the details page, and opening the tool would clear it.
        if (entry.Problem is null) OpenSelected();
        else ShowSettings(false);
    }

    private void OpenSelected()
    {
        if (_menu.Selected is not { } entry) return;
        ShowSettings(false);
        if (entry.Open() is { } error) _log.Write(entry.Info.Id, "Could not open", error);
    }

    private void OnOpenDataFolder(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Essentials")) { UseShellExecute = true });

    // ---- Backup ----

    private void OnBackUpClick(object sender, RoutedEventArgs e) { _backup.AskAndSave(this); RevealBackup(); }

    private void OnRestoreClick(object sender, RoutedEventArgs e) { _backup.AskAndRestore(this); RevealBackup(); }

    private void OnUndoRestoreClick(object sender, RoutedEventArgs e) { _backup.AskAndUndo(this); RevealBackup(); }

    /// <summary>Ends a restore once the tools run, and shows how it went. False when there was none.</summary>
    public bool FinishRestore()
    {
        if (!_backup.Finish()) return false;
        // Loading the window shows the last tool's page, so this has to come after that.
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => { ShowSettings(true); RevealBackup(); });
        return true;
    }

    /// <summary>The result appears under the buttons, which can be below the edge. Waits until it has its size.</summary>
    private void RevealBackup() => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => BackupArea.BringIntoView());

    // ---- Updates ----

    public void ShowUpdates()
    {
        ShowSettings(true);
        SettingsPage.ScrollToTop();
    }

    /// <summary>Starts the update, and shows the settings because progress and problems are there.</summary>
    private async void OnMenuUpdateClick(object sender, RoutedEventArgs e)
    {
        ShowUpdates();
        if (!_updates.IsWorking) await _updates.Press();
    }

    private async void OnUpdateClick(object sender, RoutedEventArgs e) => await _updates.Press();

    private void OnReleasePageClick(object sender, RoutedEventArgs e) => _updates.OpenPage();

    private void OnAddShortcut(object sender, RoutedEventArgs e)
    {
        try
        {
            DesktopShortcut.Create();
            ShortcutNote.Text = "Done. It's on your desktop. If you move the Essentials folder, add it again.";
        }
        catch (Exception error) when (error is COMException or System.IO.IOException or UnauthorizedAccessException)
        {
            _log.Write("app", "Could not add the desktop shortcut", error);
            ShortcutNote.Text = $"Windows didn't allow it: {error.Message}";
        }
    }

    // ---- Scrolling through the tools ----

    /// <summary>One wheel notch is one tool. Touchpads send small steps, so those add up first.</summary>
    private void OnMenuWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (Math.Sign(e.Delta) != Math.Sign(_wheel)) _wheel = 0;
        _wheel += e.Delta;
        var rows = _wheel / WheelNotch;
        if (rows == 0) return;
        _wheel -= rows * WheelNotch;
        _menu.Move(-rows);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Menu) || Menu.SelectedItem is not ToolEntry entry) return;
        _menu.Selected = entry;
        ShowSettings(false);

        // A list that moves under the pointer would put the second click of a double-click on another row.
        _revealAfterClick.Stop();
        if (Mouse.LeftButton == MouseButtonState.Pressed) _revealAfterClick.Start();
        else CentreSelected(animate: true);
    }

    /// <summary>This window does its own scrolling, so the list must not also jump when a row gets focus.</summary>
    private void OnRowBringIntoView(object sender, RequestBringIntoViewEventArgs e) => e.Handled = true;

    /// <summary>After a click, scrolls only as far as it takes to show a row that was cut off or faded.</summary>
    private void RevealSelected()
    {
        _revealAfterClick.Stop();
        if (Scroller is not { } scroller || Row(_menu.Selected) is not { } row) return;
        var top = row.TranslatePoint(default, scroller).Y;
        var overflow = top + row.ActualHeight - scroller.ViewportHeight;
        if (top < FadeHeight) ScrollMenu(scroller, scroller.VerticalOffset + top - FadeHeight, animate: true);
        else if (overflow > -FadeHeight) ScrollMenu(scroller, scroller.VerticalOffset + overflow + FadeHeight, animate: true);
    }

    private void CentreSelected(bool animate)
    {
        if (!IsLoaded || Scroller is not { } scroller || Row(_menu.Selected) is not { } row) return;
        Menu.UpdateLayout();
        var top = row.TranslatePoint(default, scroller).Y + scroller.VerticalOffset;
        ScrollMenu(scroller, top + row.ActualHeight / 2 - scroller.ViewportHeight / 2, animate);
    }

    private void ScrollMenu(ScrollViewer scroller, double target, bool animate)
    {
        target = Math.Clamp(target, 0, scroller.ScrollableHeight);
        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(MenuOffsetProperty, null);
            SetValue(MenuOffsetProperty, target);
            scroller.ScrollToVerticalOffset(target);
            return;
        }
        BeginAnimation(MenuOffsetProperty, new DoubleAnimation(scroller.VerticalOffset, target, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>Fades the list where more tools continue past the edge.</summary>
    private void OnMenuScrolled(object sender, ScrollChangedEventArgs e)
    {
        var scroller = (ScrollViewer)sender;
        if (scroller.ViewportHeight <= 0) return;
        var fade = Math.Min(0.5, FadeHeight / scroller.ViewportHeight);
        var above = scroller.VerticalOffset > 1;
        var below = scroller.VerticalOffset < scroller.ScrollableHeight - 1;
        scroller.OpacityMask = new LinearGradientBrush(
        [
            new GradientStop(above ? Colors.Transparent : Colors.Black, 0),
            new GradientStop(Colors.Black, fade),
            new GradientStop(Colors.Black, 1 - fade),
            new GradientStop(below ? Colors.Transparent : Colors.Black, 1),
        ], 90);
    }

    // ---- Keyboard ----

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && !FocusIsInTool)
        {
            Search.Focus();
            Search.SelectAll();
            e.Handled = true;
        }
        else if (Search.IsKeyboardFocused || Menu.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            switch (e.Key)
            {
                case Key.Down: _menu.Move(1); break;
                case Key.Up: _menu.Move(-1); break;
                case Key.PageDown: _menu.Move(5); break;
                case Key.PageUp: _menu.Move(-5); break;
                case Key.Enter: OpenSelected(); break;
                case Key.Escape when _menu.Query.Length > 0: _menu.Query = ""; break;
                case Key.Escape when SettingsPage.IsVisible: ShowSettings(false); break;
                default: e.Handled = false; break;
            }
            if (e.Handled && Menu.IsKeyboardFocusWithin) FocusSelectedRow();
        }
    }

    /// <summary>Typing while the menu has focus starts a search.</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!Menu.IsKeyboardFocusWithin || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        Search.Focus();
        Search.Text += e.Text;
        Search.CaretIndex = Search.Text.Length;
        e.Handled = true;
    }

    private bool FocusIsInTool => ToolView.IsKeyboardFocusWithin;

    private void FocusSelectedRow() => Row(_menu.Selected)?.Focus();

    private ListBoxItem? Row(ToolEntry? entry) =>
        entry is null ? null : Menu.ItemContainerGenerator.ContainerFromItem(entry) as ListBoxItem;

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();
}
