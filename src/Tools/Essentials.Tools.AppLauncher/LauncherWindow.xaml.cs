using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace Essentials.Tools.AppLauncher;

/// <summary>The box that opens with the shortcut. The text box keeps the focus. Keys move the selection.</summary>
internal partial class LauncherWindow : Window
{
    public static readonly DependencyProperty ShowNumbersProperty =
        DependencyProperty.Register(nameof(ShowNumbers), typeof(bool), typeof(LauncherWindow));

    private readonly AppLauncherTool _tool;
    private readonly nint _handle;
    private nint _previous;
    private ResultRow? _confirming;
    private bool _exiting;

    public LauncherWindow(AppLauncherTool tool)
    {
        InitializeComponent();
        _tool = tool;
        _tool.Changed += OnToolChanged;
        _handle = new WindowInteropHelper(this).EnsureHandle();
        Screens.RoundCorners(_handle);
        Screens.HideFromSwitcher(_handle);
        ShowResults();
    }

    /// <summary>Number labels appear while Ctrl is down, because Ctrl+1 to Ctrl+9 open a row directly.</summary>
    public bool ShowNumbers { get => (bool)GetValue(ShowNumbersProperty); set => SetValue(ShowNumbersProperty, value); }

    private ResultRow? Selected => Results.SelectedItem as ResultRow;

    public void Present(string? message = null)
    {
        var front = Screens.GetForegroundWindow();
        if (front != _handle) _previous = front;
        ShowNumbers = false;
        Query.Clear();
        ShowMessage(message);
        ShowResults();
        Screens.PlaceOnActiveScreen(_handle, Width);
        Show();
        Activate();
        Screens.SetForegroundWindow(_handle);
        Query.Focus();
        Keyboard.Focus(Query);
    }

    /// <summary>Hides the box and returns to the window the person came from.</summary>
    public void Dismiss()
    {
        if (!IsVisible) return;
        Hide();
        if (_previous != 0) Screens.SetForegroundWindow(_previous);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 should only put the box away. The tool closes it for real when the app exits.
        if (!_exiting && IsVisible)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(Dismiss);
        }
        base.OnClosing(e);
    }

    public void Shut()
    {
        _exiting = true;
        _tool.Changed -= OnToolChanged;
        Close();
    }

    // ---- Results ----

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowMessage(null);
        ShowResults();
    }

    private void OnToolChanged()
    {
        var selected = Selected?.Item.Id;
        ShowResults();
        if (Results.Items.OfType<ResultRow>().FirstOrDefault(r => r.Item.Id == selected) is { } row) Results.SelectedItem = row;
    }

    private void ShowResults()
    {
        _confirming = null;
        var found = Searcher.Search(Query.Text, _tool.Items, _tool.Usage, _tool.Settings, DateTime.UtcNow,
            CultureInfo.CurrentCulture, Environment.ExpandEnvironmentVariables);
        var rows = found.Select((result, index) => new ResultRow(result, index + 1, _tool.Settings.Pinned.Contains(result.Item.Id))).ToList();
        foreach (var row in rows)
            row.Icon = _tool.Icons.Get(row.Item, icon => Dispatcher.BeginInvoke(() => row.Icon = icon));
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Count > 0 ? 0 : -1;
        ResultsArea.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateFooter();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_confirming is { } row && row != Selected)
        {
            row.Detail = row.Item.Detail;
            _confirming = null;
        }
        UpdateFooter();
    }

    private void UpdateFooter() => Footer.Text = Selected switch
    {
        null when Query.Text.Length > 0 => "Nothing matches. Try fewer letters.",
        null => "Try an app name, a sum such as 20% of 150, or a web address.",
        { Item.Kind: ItemKind.Answer } => "Enter copies the answer",
        { Item.NeedsConfirming: true } => "Enter asks you to confirm.  Right-click for more.",
        { Item: { CanRunAsAdmin: true } } => "Enter opens it.  Ctrl+Shift+Enter opens it as administrator.  Right-click for more.",
        { Item.IsLasting: true } => "Enter opens it.  Right-click for more.",
        _ => "Enter opens it",
    };

    private void ShowMessage(string? text)
    {
        Message.Text = text ?? "";
        MessageBar.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- Opening ----

    private void Open(ResultRow? row, bool asAdmin = false)
    {
        if (row is null) return;
        if (row.Item.Kind == ItemKind.Answer)
        {
            Copy(row.Item.Target);
            return;
        }
        if (row.Item.NeedsConfirming && _confirming != row)
        {
            Results.SelectedItem = row;
            _confirming = row;
            row.Detail = $"Press Enter again to {row.Name.ToLower(CultureInfo.CurrentCulture)}";
            return;
        }
        // Lets the new app come to the front. Windows allows this only while the launcher is in front.
        Screens.AllowSetForegroundWindow(-1);
        var query = Query.Text;
        Hide();
        _tool.Open(row.Item, query, asAdmin && row.Item.CanRunAsAdmin);
    }

    private void Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            Dismiss();
        }
        catch (ExternalException) { ShowMessage("Another app is using the clipboard. Press Enter to try again."); }
    }

    // ---- Input ----

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var control = modifiers == ModifierKeys.Control;
        if (key is Key.LeftCtrl or Key.RightCtrl) ShowNumbers = true;
        e.Handled = true;
        switch (key)
        {
            case Key.Escape: Dismiss(); break;
            case Key.Enter when !e.IsRepeat: Open(Selected, modifiers == (ModifierKeys.Control | ModifierKeys.Shift)); break;
            case Key.Enter: break; // A held key must not confirm a restart.
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.Tab: Move(modifiers == ModifierKeys.Shift ? -1 : 1); break;
            case Key.Apps: ShowMenu(Selected, atMouse: false); break;
            case Key.F10 when modifiers == ModifierKeys.Shift: ShowMenu(Selected, atMouse: false); break;
            case >= Key.D1 and <= Key.D9 when control: OpenNumber(key - Key.D1); break;
            case >= Key.NumPad1 and <= Key.NumPad9 when control: OpenNumber(key - Key.NumPad1); break;
            default: e.Handled = false; break;
        }
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl) ShowNumbers = false;
    }

    private void OpenNumber(int index)
    {
        if (index < Results.Items.Count) Open((ResultRow)Results.Items[index]!);
    }

    private void Move(int rows)
    {
        var count = Results.Items.Count;
        if (count > 0) Results.SelectedIndex = (Results.SelectedIndex + rows + count) % count;
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (IsVisible) Hide();
    }

    private void OnRowClick(object sender, MouseButtonEventArgs e) => Open(RowAt(e));

    private void OnRowRightClick(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e) is not { } row) return;
        Results.SelectedItem = row;
        ShowMenu(row, atMouse: true);
        e.Handled = true;
    }

    private ResultRow? RowAt(RoutedEventArgs e) =>
        (ItemsControl.ContainerFromElement(Results, (DependencyObject)e.OriginalSource) as ListBoxItem)?.DataContext as ResultRow;

    private void ShowMenu(ResultRow? row, bool atMouse)
    {
        if (row is not { Item.IsLasting: true }) return;
        var item = row.Item;
        var menu = new ContextMenu
        {
            PlacementTarget = Results.ItemContainerGenerator.ContainerFromItem(row) as UIElement ?? Results,
            Placement = atMouse ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        Add("Open", () => Open(row));
        if (item.CanRunAsAdmin) Add("Open as administrator", () => Open(row, asAdmin: true));
        if (item.Location is not null) Add("Open file location", () => { Screens.AllowSetForegroundWindow(-1); Hide(); _tool.ShowLocation(item); });
        menu.Items.Add(new Separator());
        Add(_tool.Settings.Pinned.Contains(item.Id) ? "Unpin" : "Pin to the top", () => _tool.TogglePin(item));
        Add("Hide from results", () => _tool.Hide(item));
        menu.Closed += (_, _) => Query.Focus();
        menu.IsOpen = true;

        void Add(string text, Action action)
        {
            var entry = new MenuItem { Header = text };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
        }
    }
}
