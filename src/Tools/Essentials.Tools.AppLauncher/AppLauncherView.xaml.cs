using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Essentials.Core;
using Microsoft.Win32;

namespace Essentials.Tools.AppLauncher;

/// <summary>The tool's page in Essentials: the shortcut, options and the person's own entries.</summary>
internal partial class AppLauncherView : UserControl
{
    private readonly AppLauncherTool _tool;
    private bool _capturing;
    private string? _shortcutProblem;

    public AppLauncherView(AppLauncherTool tool)
    {
        InitializeComponent();
        _tool = tool;
        EngineBox.ItemsSource = Enum.GetValues<SearchEngine>();
        AdminWarning.Visibility = Environment.IsPrivilegedProcess ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _tool.Changed -= Update;
        _tool.Changed += Update;
        Update();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _tool.Changed -= Update;
        if (_capturing) EndCapture();
    }

    private void Update()
    {
        var settings = _tool.Settings;
        PauseBox.IsChecked = settings.PauseInFullscreen;
        SettingsBox.IsChecked = settings.ShowWindowsSettings;
        EngineBox.SelectedItem = settings.WebSearch;
        CustomList.ItemsSource = settings.Custom.ToArray();
        FolderList.ItemsSource = settings.Folders.ToArray();
        HiddenList.ItemsSource = settings.Hidden.ToArray();
        HiddenArea.Visibility = settings.Hidden.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var found = _tool.Items.Count(i => i.Kind is ItemKind.App or ItemKind.Game or ItemKind.Custom);
        LearnedText.Text = $"{found} apps and games found. The ones you open often move up. This stays on your PC.";
        ForgetButton.IsEnabled = _tool.Usage.Apps.Count > 0;
        UpdateShortcut();
    }

    // ---- The shortcut ----

    private void UpdateShortcut()
    {
        ChangeButton.Content = _capturing ? "Cancel" : "Change shortcut";
        if (_capturing)
        {
            ShortcutText.Text = "Press the new keys";
            ShortcutNote.Text = _shortcutProblem ?? "Hold Ctrl, Alt or Win and press another key.";
            return;
        }
        ShortcutText.Text = _tool.Shortcut?.ToString() ?? "No shortcut";
        ShortcutNote.Text = _shortcutProblem ?? (_tool.Shortcut, _tool.Settings.Shortcut) switch
        {
            (null, { } wanted) => $"Another app is using {wanted}. Choose different keys.",
            (null, null) => "Other apps use all the usual keys. Choose your own.",
            ({ } used, null) when used.ToString() != "Alt+Space" => "Another app is using Alt+Space, so these keys were picked instead.",
            _ => "Opens the launcher from anywhere while Essentials is running.",
        };
    }

    private void OnChangeClick(object sender, RoutedEventArgs e)
    {
        if (_capturing)
        {
            EndCapture();
            return;
        }
        // Released first, or pressing the current keys would open the launcher instead.
        _tool.ReleaseShortcut();
        _capturing = true;
        _shortcutProblem = null;
        ChangeButton.Focus();
        UpdateShortcut();
    }

    private void OnCaptureKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturing) return;
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var modifiers = Keyboard.Modifiers;
        if (key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift) return; // Leaving by keyboard cancels.
        e.Handled = true;
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            EndCapture();
            return;
        }

        // WPF and Essentials number the modifier keys the same way as Windows.
        var wanted = new Hotkey((HotkeyModifiers)(int)modifiers, KeyInterop.VirtualKeyFromKey(key));
        if (!Hotkey.TryParse(wanted.ToString(), out var hotkey) || hotkey != wanted)
        {
            _shortcutProblem = "That needs Ctrl, Alt or Win with a letter, number, Space or function key.";
            UpdateShortcut();
            return;
        }
        if (_tool.TryChangeShortcut(hotkey))
        {
            _shortcutProblem = null;
            _capturing = false;
        }
        else
        {
            _tool.ReleaseShortcut();
            _shortcutProblem = $"Windows or another app is using {hotkey}. Try different keys.";
        }
        UpdateShortcut();
    }

    private void OnCaptureLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_capturing) EndCapture();
    }

    private void EndCapture()
    {
        _capturing = false;
        _shortcutProblem = null;
        _tool.RegisterShortcut();
        UpdateShortcut();
    }

    private void OnTryClick(object sender, RoutedEventArgs e) => _tool.ShowLauncher();

    // ---- Options ----

    private void OnOptionClick(object sender, RoutedEventArgs e)
    {
        _tool.Settings.PauseInFullscreen = PauseBox.IsChecked == true;
        _tool.Settings.ShowWindowsSettings = SettingsBox.IsChecked == true;
        _tool.Save();
    }

    private void OnEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EngineBox.SelectedItem is not SearchEngine engine || engine == _tool.Settings.WebSearch) return;
        _tool.Settings.WebSearch = engine;
        _tool.Save();
    }

    // ---- The person's own entries ----

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose what to open", DereferenceLinks = false };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        TargetBox.Text = dialog.FileName;
        if (NameBox.Text.Length == 0) NameBox.Text = System.IO.Path.GetFileNameWithoutExtension(dialog.FileName);
    }

    private void OnAddCustom(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var target = TargetBox.Text.Trim().Trim('"');
        CustomProblem.Text = name.Length == 0 ? "Give it a name."
            : target.Length == 0 ? "Say what it opens."
            : _tool.Settings.Custom.Any(c => c.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ? "That name is taken."
            : "";
        if (CustomProblem.Text.Length > 0) return;

        _tool.Settings.Custom.Add(new CustomShortcut { Name = name, Target = Address.Web(target) ?? target, Arguments = ArgumentsBox.Text.Trim() });
        NameBox.Clear();
        TargetBox.Clear();
        ArgumentsBox.Clear();
        SaveAndRefresh();
    }

    private void OnRemoveCustom(object sender, RoutedEventArgs e)
    {
        var shortcut = Entry<CustomShortcut>(sender);
        _tool.Settings.Custom.Remove(shortcut);
        _tool.Settings.Pinned.Remove(shortcut.ToItem().Id);
        SaveAndRefresh();
    }

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder with programs" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        if (_tool.Settings.Folders.Contains(dialog.FolderName, StringComparer.OrdinalIgnoreCase)) return;
        _tool.Settings.Folders.Add(dialog.FolderName);
        SaveAndRefresh();
    }

    private void OnRemoveFolder(object sender, RoutedEventArgs e)
    {
        _tool.Settings.Folders.Remove(Entry<string>(sender));
        SaveAndRefresh();
    }

    private void OnUnhide(object sender, RoutedEventArgs e)
    {
        _tool.Settings.Hidden.Remove(Entry<HiddenItem>(sender));
        _tool.Save();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _tool.Refresh();

    private void OnForgetClick(object sender, RoutedEventArgs e) => _tool.ForgetUse();

    private void SaveAndRefresh()
    {
        _tool.Save();
        _tool.Refresh();
    }

    private static T Entry<T>(object button) => (T)((FrameworkElement)button).DataContext;
}
