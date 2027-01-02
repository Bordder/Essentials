using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Essentials.Tools.AppLauncher;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>The box that opens with the shortcut. The search box keeps the focus. Keys move the selection.</summary>
internal partial class PopupWindow : Window
{
    private readonly ClipboardHistoryTool _tool;
    private readonly nint _handle;
    private nint _previous;
    private bool _pinnedOnly;
    private bool _exiting;

    public PopupWindow(ClipboardHistoryTool tool)
    {
        InitializeComponent();
        _tool = tool;
        _tool.HistoryChanged += OnHistoryChanged;
        _handle = new WindowInteropHelper(this).EnsureHandle();
        Screens.RoundCorners(_handle);
        Screens.HideFromSwitcher(_handle);
    }

    private HistoryRow? Selected => Results.SelectedItem as HistoryRow;

    public void Present(string? message = null)
    {
        var front = Screens.GetForegroundWindow();
        if (front != _handle) _previous = front;
        Results.Tag = null;
        _pinnedOnly = false;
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
        // First, while this window is in front: Windows only lets the front window pass its place on.
        if (_previous != 0) Screens.SetForegroundWindow(_previous);
        Hide();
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
        _tool.HistoryChanged -= OnHistoryChanged;
        Close();
    }

    // ---- Results ----

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowMessage(null);
        ShowResults();
    }

    private void OnHistoryChanged()
    {
        if (!IsVisible) return;
        var index = Results.SelectedIndex;
        var id = Selected?.Entry.Id;
        ShowResults();
        // After a delete the next row takes the place of the one that went.
        if (Results.Items.OfType<HistoryRow>().FirstOrDefault(r => r.Entry.Id == id) is { } row) Results.SelectedItem = row;
        else if (Results.Items.Count > 0) Results.SelectedIndex = Math.Clamp(index, 0, Results.Items.Count - 1);
        if (Selected is { } selected) Results.ScrollIntoView(selected);
    }

    private void ShowResults()
    {
        var words = History.Words(Query.Text);
        var rows = _tool.History.Search(Query.Text, _pinnedOnly ? EntryFilter.Pinned : EntryFilter.Everything)
            .Select((entry, index) => new HistoryRow(entry, words, index + 1, _tool.Pictures)).ToList();
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Count > 0 ? 0 : -1;
        if (rows.Count > 0) Results.ScrollIntoView(rows[0]);
        ResultsArea.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PinnedButton.SetResourceReference(StyleProperty, _pinnedOnly ? "PrimaryButton" : "PlainButton");
        Footer.Text = rows.Count > 0
                ? $"Enter {(_tool.Settings.PasteAfterPick ? "pastes" : "copies")}.  Shift+Enter without formatting.  Ctrl+P pins.  Ctrl+Delete deletes."
            : Query.Text.Length > 0 ? "Nothing matches. Try fewer letters."
            : _pinnedOnly ? "Nothing is pinned yet. Press Tab to go back, then Ctrl+P on something you want to keep."
            : "Nothing here yet. Copy something, then open this again.";
    }

    private void ShowMessage(string? text)
    {
        Message.Text = text ?? "";
        MessageBar.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void TogglePinnedOnly()
    {
        _pinnedOnly = !_pinnedOnly;
        ShowResults();
    }

    private void OnPinnedClick(object sender, RoutedEventArgs e) => TogglePinnedOnly();

    // ---- Picking ----

    private async void Pick(HistoryRow? row, bool plain = false, bool onlyCopy = false)
    {
        if (row is null) return;
        if (_tool.Copy(row.Entry, plain) is { } problem)
        {
            ShowMessage(problem);
            return;
        }
        var target = _previous;
        Dismiss();
        if (!onlyCopy && _tool.Settings.PasteAfterPick) await Paster.PasteInto(target);
    }

    // ---- Input ----

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var control = modifiers == ModifierKeys.Control;
        if (key is Key.LeftCtrl or Key.RightCtrl) Results.Tag = "Numbers";
        e.Handled = true;
        switch (key)
        {
            case Key.Escape: Dismiss(); break;
            case Key.Enter when !e.IsRepeat: Pick(Selected, plain: modifiers == ModifierKeys.Shift); break;
            case Key.Enter: break;
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: Move(6, wrap: false); break;
            case Key.PageUp: Move(-6, wrap: false); break;
            case Key.Tab when modifiers is ModifierKeys.None or ModifierKeys.Shift: TogglePinnedOnly(); break;
            case Key.P when control: if (Selected is { } pin) _tool.TogglePin(pin.Entry); break;
            case Key.Delete when control: if (Selected is { } gone) _tool.Delete(gone.Entry); break;
            case Key.C when control && Query.SelectionLength == 0: Pick(Selected, onlyCopy: true); break;
            case Key.Apps: ShowMenu(Selected, atMouse: false); break;
            case Key.F10 when modifiers == ModifierKeys.Shift: ShowMenu(Selected, atMouse: false); break;
            case >= Key.D1 and <= Key.D9 when control: PickNumber(key - Key.D1); break;
            case >= Key.NumPad1 and <= Key.NumPad9 when control: PickNumber(key - Key.NumPad1); break;
            default: e.Handled = false; break;
        }
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl) Results.Tag = null;
    }

    private void PickNumber(int index)
    {
        if (index < Results.Items.Count) Pick((HistoryRow)Results.Items[index]!);
    }

    private void Move(int rows, bool wrap = true)
    {
        var count = Results.Items.Count;
        if (count == 0) return;
        var next = Results.SelectedIndex + rows;
        Results.SelectedIndex = wrap ? (next + count) % count : Math.Clamp(next, 0, count - 1);
        Results.ScrollIntoView(Results.SelectedItem);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (IsVisible) Hide();
    }

    private void OnRowClick(object sender, MouseButtonEventArgs e) => Pick(RowMenu.RowAt(Results, e));

    private void OnRowRightClick(object sender, MouseButtonEventArgs e)
    {
        if (RowMenu.RowAt(Results, e) is not { } row) return;
        Results.SelectedItem = row;
        ShowMenu(row, atMouse: true);
        e.Handled = true;
    }

    private void ShowMenu(HistoryRow? row, bool atMouse)
    {
        if (row is null) return;
        var menu = new ContextMenu
        {
            PlacementTarget = Results.ItemContainerGenerator.ContainerFromItem(row) as UIElement ?? Results,
            Placement = atMouse ? PlacementMode.MousePoint : PlacementMode.Bottom,
        };
        var pastes = _tool.Settings.PasteAfterPick;
        if (pastes) RowMenu.Add(menu, "Paste", () => Pick(row));
        if (row.Entry.Html is not null || row.Entry.Rtf is not null)
            RowMenu.Add(menu, pastes ? "Paste without formatting" : "Copy without formatting", () => Pick(row, plain: true));
        RowMenu.Add(menu, "Copy", () => Pick(row, onlyCopy: true));
        if (row.Entry.Kind == EntryKind.Link) RowMenu.Add(menu, "Open link", () => { Hide(); ClipboardHistoryTool.OpenLink(row.Entry); });
        menu.Items.Add(new Separator());
        RowMenu.AddCommon(menu, _tool, row.Entry);
        menu.Closed += (_, _) => Query.Focus();
        menu.IsOpen = true;
    }
}

/// <summary>What the lists in the pop-up and on the page share.</summary>
internal static class RowMenu
{
    public static HistoryRow? RowAt(ListBox list, RoutedEventArgs e) =>
        (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) as ListBoxItem)?.DataContext as HistoryRow;

    public static void Add(ContextMenu menu, string text, Action action)
    {
        var item = new MenuItem { Header = text.Replace("_", "__") };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    public static void AddCommon(ContextMenu menu, ClipboardHistoryTool tool, Entry entry)
    {
        Add(menu, entry.Pinned ? "Unpin" : "Pin", () => tool.TogglePin(entry));
        Add(menu, "Delete", () => tool.Delete(entry));
        if (entry.App is { Length: > 0 } app && app != "Essentials" && !tool.Settings.IgnoredApps.Contains(app, StringComparer.OrdinalIgnoreCase))
            Add(menu, $"Never save from {Describe.App(app)}", () => tool.IgnoreApp(app));
    }
}
