using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Essentials.Tools.VolumeMixer.UI;

public partial class MixerView : UserControl
{
    private readonly MixerModel _mixer;
    private readonly ShortcutsModel _shortcuts;
    private Window? _window;

    public MixerView(MixerModel mixer, ShortcutsModel shortcuts)
    {
        InitializeComponent();
        _mixer = mixer;
        _shortcuts = shortcuts;
        DataContext = mixer;
        ShortcutList.ItemsSource = shortcuts.Rows;

        Loaded += (_, _) =>
        {
            if (_window is not null) return;
            _window = Window.GetWindow(this);
            if (_window is not null) _window.StateChanged += OnWindowState;
            _mixer.Attach();
            UpdateWatching();
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null) _window.StateChanged -= OnWindowState;
            _window = null;
            _mixer.Detach();
            _mixer.Watch(false);
            _shortcuts.Pause(false);
        };
        IsVisibleChanged += (_, _) => UpdateWatching();
    }

    private void OnWindowState(object? sender, EventArgs e) => UpdateWatching();

    /// <summary>Meters only run while they can be seen, so the mixer costs nothing behind a game.</summary>
    private void UpdateWatching() =>
        _mixer.Watch(IsVisible && _window is { WindowState: not WindowState.Minimized });

    private void OnShortcutFocus(object sender, KeyboardFocusChangedEventArgs e) => _shortcuts.Pause(true);

    private void OnShortcutBlur(object sender, KeyboardFocusChangedEventArgs e) => _shortcuts.Pause(false);

    /// <summary>Scrolling the page must not change a device that happens to be under the pointer.</summary>
    private void OnDeviceWheel(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen) return;
        e.Handled = true;
        ((UIElement)VisualTreeHelper.GetParent((DependencyObject)sender)).RaiseEvent(
            new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }
}
