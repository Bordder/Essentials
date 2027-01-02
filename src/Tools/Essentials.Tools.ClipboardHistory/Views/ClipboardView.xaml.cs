using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>The tool's page: the whole history with a preview, and the settings.</summary>
internal partial class ClipboardView : UserControl
{
    private const int PreviewLength = 100_000;

    private sealed record Days(int Count, string Name) { public override string ToString() => Name; }
    private sealed record Ignored(string Process, string Name);

    private static readonly Days[] DayChoices =
        [new(1, "1 day"), new(7, "7 days"), new(30, "30 days"), new(90, "90 days"), new(0, "Never")];

    private readonly ClipboardHistoryTool _tool;
    private readonly DispatcherTimer _ages = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool _filling;
    private string? _shown;

    public ClipboardView(ClipboardHistoryTool tool)
    {
        _tool = tool;
        _filling = true;
        InitializeComponent();
        FilterBox.ItemsSource = Enum.GetValues<EntryFilter>();
        FilterBox.SelectedIndex = 0;
        DaysBox.ItemsSource = DayChoices;
        ShortcutBox.Chosen = tool.ChangeShortcut;
        _ages.Tick += (_, _) =>
        {
            foreach (HistoryRow row in Results.Items) row.Refresh();
        };
        _filling = false;
    }

    private HistoryRow? Selected => Results.SelectedItem as HistoryRow;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        OnUnloaded(sender, e);
        _tool.HistoryChanged += ShowHistory;
        _tool.SettingsChanged += ShowSettings;
        ShowSettings();
        ShowHistory();
        _ages.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _tool.HistoryChanged -= ShowHistory;
        _tool.SettingsChanged -= ShowSettings;
        _ages.Stop();
    }

    // ---- The state ----

    private void ShowState()
    {
        var on = _tool.Settings.On;
        var shortcut = _tool.Settings.Shortcut;
        StateText.Text = !on ? "Clipboard history is off" : _tool.HasShortcut ? $"Press {shortcut} anywhere" : "Clipboard history is on";
        StateNote.Text = !on ? "Turn it on to keep what you copy, so you can search it and paste it again. It stays on this PC, and copies that password managers mark as private are left out."
            : _tool.Note ?? (_tool.HasShortcut ? "Type to search, then press Enter to paste. Everything you copy is saved here."
            : shortcut.Length > 0 ? $"Another app is using {shortcut}. Choose different keys in Settings." : "It has no shortcut. You can choose one in Settings.");
        OnButton.Content = on ? "Turn off" : "Turn on";
        OnButton.SetResourceReference(StyleProperty, on ? "PlainButton" : "PrimaryButton");
        OpenButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOnClick(object sender, RoutedEventArgs e) => _tool.SetOn(!_tool.Settings.On);
    private void OnOpenClick(object sender, RoutedEventArgs e) => _tool.ShowPopup();

    // ---- The history ----

    private void ShowHistory()
    {
        ShowState();
        var id = Selected?.Entry.Id;
        var index = Results.SelectedIndex;
        var words = History.Words(Query.Text);
        var filter = FilterBox.SelectedItem is EntryFilter chosen ? chosen : EntryFilter.Everything;
        var rows = _tool.History.Search(Query.Text, filter).Select(entry => new HistoryRow(entry, words, int.MaxValue, _tool.Pictures)).ToList();
        Results.ItemsSource = rows;
        var row = rows.Find(r => r.Entry.Id == id) ?? (rows.Count > 0 ? rows[Math.Clamp(index, 0, rows.Count - 1)] : null);
        Results.SelectedItem = row;
        if (row is not null && id is not null) Results.ScrollIntoView(row);
        Preview.Visibility = row is null ? Visibility.Hidden : Visibility.Visible;
        EmptyText.Visibility = row is null ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _tool.History.Entries.Count > 0 ? "Nothing matches."
            : _tool.Settings.On ? "Nothing here yet. Copy something in any app and it shows up here." : "Nothing is saved.";

        var loose = _tool.History.Entries.Count(e => !e.Pinned);
        ClearButton.Content = "Delete everything except pinned";
        ClearButton.IsEnabled = loose > 0;
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Results.SelectedItem = null;
        ShowSettingsArea(false);
        ShowHistory();
    }

    private void OnQueryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Up) || Results.Items.Count == 0) return;
        Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Results.Items.Count - 1);
        Results.ScrollIntoView(Results.SelectedItem);
        e.Handled = true;
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        Results.SelectedItem = null;
        ShowSettingsArea(false);
        ShowHistory();
    }

    private async void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is not { } row) return;
        var entry = row.Entry;
        PinButton.Content = entry.Pinned ? "Unpin" : "Pin";
        if (_shown == entry.Id) return; // the list was filled again, and the same entry is still selected
        _shown = entry.Id;
        ActionNote.Text = "";
        LinkButton.Visibility = entry.Kind == EntryKind.Link ? Visibility.Visible : Visibility.Collapsed;
        FullText.Visibility = row.IsPicture ? Visibility.Collapsed : Visibility.Visible;
        FullPicture.Visibility = row.IsPicture ? Visibility.Visible : Visibility.Collapsed;
        FullPicture.Source = null;
        FullText.Text = entry.Kind == EntryKind.Files ? string.Join(Environment.NewLine, entry.Files)
            : entry.Text.Length > PreviewLength ? entry.Text[..PreviewLength] + "…" : entry.Text;
        FullText.ScrollToHome();
        if (!row.IsPicture) return;
        var picture = await _tool.Pictures.Full(entry.Id);
        if (Selected?.Entry.Id != entry.Id) return;
        FullPicture.Source = picture;
        if (picture is null) ActionNote.Text = "That picture can't be read any more.";
    }

    private void Copy(bool plain = false)
    {
        if (Selected is { } row) ActionNote.Text = _tool.Copy(row.Entry, plain) ?? "Copied. Press Ctrl+V where you want it.";
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) => Copy();
    private void OnPinClick(object sender, RoutedEventArgs e) { if (Selected is { } row) _tool.TogglePin(row.Entry); }
    private void OnLinkClick(object sender, RoutedEventArgs e) { if (Selected is { } row) ClipboardHistoryTool.OpenLink(row.Entry); }
    private void OnDeleteClick(object sender, RoutedEventArgs e) { if (Selected is { } row) _tool.Delete(row.Entry); }

    // The rows never take the focus, so that it stays in the search box. That means they don't select themselves either.
    private void OnRowPressed(object sender, MouseButtonEventArgs e)
    {
        if (RowMenu.RowAt(Results, e) is { } row) Results.SelectedItem = row;
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowMenu.RowAt(Results, e) is not null) Copy();
    }

    private void OnRowRightClick(object sender, MouseButtonEventArgs e)
    {
        if (RowMenu.RowAt(Results, e) is not { } row) return;
        Results.SelectedItem = row;
        var menu = new ContextMenu { PlacementTarget = Results, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        RowMenu.Add(menu, "Copy", () => Copy());
        if (row.Entry.Html is not null || row.Entry.Rtf is not null) RowMenu.Add(menu, "Copy without formatting", () => Copy(plain: true));
        RowMenu.AddCommon(menu, _tool, row.Entry);
        menu.IsOpen = true;
        e.Handled = true;
    }

    // ---- Settings ----

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowSettingsArea(SettingsArea.Visibility != Visibility.Visible);

    private void ShowSettingsArea(bool show)
    {
        SettingsArea.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        HistoryArea.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        SettingsButton.Content = show ? "Back to history" : "Settings";
    }

    private void ShowSettings()
    {
        _filling = true;
        var settings = _tool.Settings;
        ShortcutBox.Text = settings.Shortcut.Length == 0 ? "None" : settings.Shortcut;
        PasteBox.IsChecked = settings.PasteAfterPick;
        PicturesBox.IsChecked = settings.SavePictures;
        RestartBox.IsChecked = settings.KeepAfterRestart;
        DaysBox.SelectedItem = DayChoices.FirstOrDefault(d => d.Count == settings.KeepDays);
        IgnoredList.ItemsSource = settings.IgnoredApps.Select(app => new Ignored(app, Describe.App(app))).ToArray();
        _filling = false;
        ShowState();
    }

    private void OnOptionClick(object sender, RoutedEventArgs e)
    {
        _tool.Settings.PasteAfterPick = PasteBox.IsChecked == true;
        _tool.Settings.SavePictures = PicturesBox.IsChecked == true;
        _tool.Settings.KeepAfterRestart = RestartBox.IsChecked == true;
        _tool.SaveSettings();
    }

    private void OnDaysChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || DaysBox.SelectedItem is not Days days) return;
        _tool.Settings.KeepDays = days.Count;
        _tool.SaveSettings();
        _tool.Trim();
    }

    private void OnRemoveIgnored(object sender, RoutedEventArgs e)
    {
        _tool.Settings.IgnoredApps.Remove(((Ignored)((FrameworkElement)sender).DataContext).Process);
        _tool.SaveSettings();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        var count = _tool.History.Entries.Count(entry => !entry.Pinned);
        var answer = MessageBox.Show(Window.GetWindow(this)!, $"Delete {count:N0} entries? This can't be undone. Pinned entries stay.",
            "Essentials", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK) _tool.Clear();
    }
}
