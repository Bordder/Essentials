using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Essentials.Tools.Taskbar;

public partial class TaskbarView : UserControl
{
    private readonly TaskbarModel _model;
    private readonly Action<string, Exception?> _log;
    private Window? _window;

    public TaskbarView(TaskbarModel model, WindowsVersion version, Action<string, Exception?> log)
    {
        InitializeComponent();
        _model = model;
        _log = log;
        DataContext = model;
        VersionText.Text = $"Windows {(version.Is11 ? 11 : 10)}, build {version.Build}.{version.Revision}";
        BarGroups.ItemsSource = Groups(Page.Taskbar);
        StartGroups.ItemsSource = Groups(Page.Start);
        MissingPanel.Visibility = model.Missing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        model.PropertyChanged += (_, _) => ShowMessage();
        ShowMessage();
        // In a small window the settings need the room more than the drawing does.
        SizeChanged += (_, e) => Drawing.Visibility = e.NewSize.Width < 600 || e.NewSize.Height < 440 ? Visibility.Collapsed : Visibility.Visible;

        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null) _window.Activated += OnWindowActivated;
            _model.Reload();
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null) _window.Activated -= OnWindowActivated;
            _window = null;
        };
    }

    private sealed record Group(string Name, Row[] Rows);

    private Group[] Groups(Page page) =>
        [.. _model.Rows.Where(r => r.Setting.Page == page).GroupBy(r => r.Setting.Group).Select(g => new Group(g.Key, [.. g]))];

    /// <summary>The person may be coming back from Windows' own Settings app.</summary>
    private void OnWindowActivated(object? sender, EventArgs e) => _model.Reload();

    private void ShowMessage()
    {
        MessageText.Text = _model.Message ?? "Changes apply straight away. If one does not show, restart the taskbar.";
        MessageText.SetResourceReference(TextBlock.ForegroundProperty, _model.IsProblem ? "ProblemBrush" : "TextBrush");
    }

    private void OnUndo(object sender, RoutedEventArgs e) => _model.Undo();

    private void OnRestore(object sender, RoutedEventArgs e) => _model.Restore();

    private async void OnRestart(object sender, RoutedEventArgs e)
    {
        if (!Ask("Restart the taskbar?\n\nOpen File Explorer windows will close, and any file copy still running in them will stop.")) return;
        RestartButton.IsEnabled = false;
        try
        {
            _model.Show(null, "Restarting the taskbar. The screen may go blank for a few seconds.");
            var problem = await Task.Run(ShellRestarter.Restart);
            _model.Show(problem, "The taskbar has restarted.");
        }
        catch (Exception error)
        {
            _log("Could not restart the taskbar", error);
            _model.Show($"The taskbar could not be restarted: {error.Message}", "");
        }
        finally { RestartButton.IsEnabled = true; }
    }

    private void OnLink(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo((string)((Button)sender).Tag) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception error)
        {
            _log("Could not open Windows settings", error);
            _model.Show("Windows would not open its settings.", "");
        }
    }

    private void OnSaveSetup(object sender, RoutedEventArgs e) => SaveSetup();

    private void OnSetupNameKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        SaveSetup();
        e.Handled = true;
    }

    private void SaveSetup()
    {
        var name = SetupName.Text.Trim();
        if (_model.Setups.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) && !Ask($"Replace the saved setup “{name}”?")) return;
        _model.SaveSetup(name);
        if (!_model.IsProblem) SetupName.Clear();
    }

    private void OnUseSetup(object sender, RoutedEventArgs e) => _model.ApplySetup((Setup)((Button)sender).DataContext);

    private void OnDeleteSetup(object sender, RoutedEventArgs e)
    {
        var setup = (Setup)((Button)sender).DataContext;
        if (Ask($"Delete the saved setup “{setup.Name}”?")) _model.DeleteSetup(setup);
    }

    private bool Ask(string question) =>
        MessageBox.Show(Window.GetWindow(this)!, question, "Taskbar & Start", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
}
