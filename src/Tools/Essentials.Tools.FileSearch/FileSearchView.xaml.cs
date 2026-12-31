using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Essentials.Core;
using Essentials.FileIndex;
using Microsoft.Win32;

namespace Essentials.Tools.FileSearch;

public partial class FileSearchView : UserControl
{
    private static readonly KeyValuePair<string, string>[] Help =
    [
        new("\"annual report\"", "These words together"),
        new("report -draft", "Leaves out names with draft"),
        new("*.mp4", "Every name that ends this way"),
        new("ext:jpg;png", "Only these file types"),
        new("size:>100mb", "Bigger than 100 MB. Also size:1mb..5mb"),
        new("date:week", "Changed in the past 7 days. Also date:2026-12"),
        new("downloads\\", "Anywhere inside a folder called Downloads"),
        new("cat|dog", "Either word"),
    ];

    private readonly FileSearchTool _tool;
    private readonly SearchModel _model;
    private readonly DispatcherTimer _driveRefresh;
    private Point? _dragStart;

    public FileSearchView(FileSearchTool tool)
    {
        _tool = tool;
        _model = new SearchModel(tool);
        InitializeComponent();
        DataContext = _model;
        Examples.ItemsSource = Help;
        _driveRefresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _driveRefresh.Tick += (_, _) => RefreshDriveStatus();
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SearchModel.Problem)) ShowNotice(_model.Problem);
            if (e.PropertyName is nameof(SearchModel.HasNoMatches) or nameof(SearchModel.IsScanning))
                NoMatchHint.Text = _model.IsScanning ? "The scan is still running, so it may turn up in a moment." : "Try fewer letters, or set the filters above back to everything.";
        };
        Loaded += (_, _) =>
        {
            _tool.SetUp += ShowFirstPage;
            _model.Resume();
            if (OptionsPage.IsVisible) _driveRefresh.Start();
            else ShowFirstPage();
        };
        Unloaded += (_, _) =>
        {
            _tool.SetUp -= ShowFirstPage;
            _model.Pause();
            _driveRefresh.Stop();
        };
    }

    /// <summary>Set by the search window, which closes on Escape and after opening something.</summary>
    public Action? Done { get; set; }

    private nint WindowHandle => Window.GetWindow(this) is { } window ? new WindowInteropHelper(window).Handle : 0;

    public void FocusSearch()
    {
        if (!SearchPage.IsVisible) return;
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    // ---- Pages ----

    private void ShowFirstPage() => ShowPage(_tool.Settings.IsSetUp ? SearchPage : WelcomePage);

    private void ShowPage(FrameworkElement page)
    {
        foreach (var each in new FrameworkElement[] { SearchPage, WelcomePage, OptionsPage })
            each.Visibility = each == page ? Visibility.Visible : Visibility.Collapsed;
        if (page == OptionsPage) _driveRefresh.Start(); else _driveRefresh.Stop();
        if (page == SearchPage) Dispatcher.BeginInvoke(FocusSearch, DispatcherPriority.Input);
    }

    private void ShowNotice(string? text)
    {
        Notice.Text = text ?? "";
        Notice.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnSetUpFast(object sender, RoutedEventArgs e)
    {
        _tool.FinishSetUp();
        ShowNotice(await FastScan.RunAsync(_tool, WindowHandle));
    }

    private void OnSetUpNormal(object sender, RoutedEventArgs e) => _tool.FinishSetUp();

    // ---- Results ----

    private IReadOnlyList<ResultRow> Selected => [.. List.SelectedItems.Cast<ResultRow>().OrderBy(r => List.Items.IndexOf(r))];

    private void OnColumn(object sender, RoutedEventArgs e) => _model.SortByColumn(Enum.Parse<SortBy>((string)((Button)sender).Tag));

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) Open();
    }

    private void OnOpen(object sender, RoutedEventArgs e) => Open();
    private void OnShowInFolder(object sender, RoutedEventArgs e) => ShowInFolder();
    private void OnCopyPath(object sender, RoutedEventArgs e) => Act(ShellActions.CopyPaths);
    private void OnCopyFile(object sender, RoutedEventArgs e) => Act(ShellActions.CopyFiles);
    private void OnRecycle(object sender, RoutedEventArgs e) => Act(rows => ShellActions.Recycle(rows, WindowHandle));

    private void OnProperties(object sender, RoutedEventArgs e)
    {
        if (Selected is [var first, ..]) ShellActions.ShowProperties(first, WindowHandle);
    }

    private void Open()
    {
        // Enter in the search box opens the best match.
        if (List.SelectedItems.Count == 0 && List.Items.Count > 0) List.SelectedIndex = 0;
        if (Act(ShellActions.Open)) Done?.Invoke();
    }

    private void ShowInFolder()
    {
        if (List.SelectedItems.Count == 0 && List.Items.Count > 0) List.SelectedIndex = 0;
        if (Act(rows => ShellActions.ShowInFolder(rows[0]))) Done?.Invoke();
    }

    private bool Act(Func<IReadOnlyList<ResultRow>, string?> action)
    {
        var rows = Selected;
        if (rows.Count == 0) return false;
        var problem = action(rows);
        ShowNotice(problem);
        return problem is null;
    }

    private void OnMenuOpening(object sender, ContextMenuEventArgs e) => e.Handled = List.SelectedItems.Count == 0;

    // ---- Dragging files out ----

    private void OnListMouseDown(object sender, MouseButtonEventArgs e) =>
        _dragStart = RowUnder(e.OriginalSource) is { IsSelected: true } ? e.GetPosition(List) : null;

    private void OnListMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) { _dragStart = null; return; }
        if (_dragStart is not { } start) return;
        var moved = e.GetPosition(List) - start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        var files = Selected.Select(r => r.Path).ToArray();
        // No move: dragging should never take a file away from where it is.
        if (files.Length > 0) DragDrop.DoDragDrop(List, new DataObject(DataFormats.FileDrop, files), DragDropEffects.Copy | DragDropEffects.Link);
    }

    private static ListBoxItem? RowUnder(object source)
    {
        for (var at = source as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is ListBoxItem row) return row;
        return null;
    }

    // ---- Keyboard ----

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!SearchPage.IsVisible)
        {
            if (e.Key == Key.Escape && Done is not null) { Done(); e.Handled = true; }
            return;
        }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var inBox = SearchBox.IsKeyboardFocused;
        var inList = List.IsKeyboardFocusWithin;
        e.Handled = true;
        switch (key)
        {
            case Key.F when modifiers == ModifierKeys.Control: FocusSearch(); break;
            case Key.Escape when _model.Text.Length > 0: _model.Text = ""; FocusSearch(); break;
            case Key.Escape when Done is not null: Done(); break;
            case Key.Down when inBox && List.Items.Count > 0: FocusRow(Math.Max(0, List.SelectedIndex)); break;
            case Key.Up when inList && List.SelectedIndex <= 0 && modifiers == ModifierKeys.None: SearchBox.Focus(); break;
            case Key.Enter when (inBox || inList) && modifiers == ModifierKeys.None: Open(); break;
            case Key.Enter when (inBox || inList) && modifiers == ModifierKeys.Control: ShowInFolder(); break;
            case Key.Enter when inList && modifiers == ModifierKeys.Alt: OnProperties(sender, e); break;
            case Key.C when inList && modifiers == ModifierKeys.Control: Act(ShellActions.CopyFiles); break;
            case Key.C when (inList || inBox) && modifiers == (ModifierKeys.Control | ModifierKeys.Shift): Act(ShellActions.CopyPaths); break;
            case Key.Delete when inList && modifiers == ModifierKeys.None: Act(rows => ShellActions.Recycle(rows, WindowHandle)); break;
            case Key.Space when inList && modifiers == ModifierKeys.None: Type(" "); break; // the list would select with it
            case Key.Back when inList: SearchBox.Focus(); SearchBox.CaretIndex = SearchBox.Text.Length; break;
            default: e.Handled = false; break;
        }
    }

    /// <summary>Typing while the results or a filter have focus goes on with the search.</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!SearchPage.IsVisible || SearchBox.IsKeyboardFocused || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        Type(e.Text);
        e.Handled = true;
    }

    private void Type(string text)
    {
        SearchBox.Focus();
        SearchBox.Text += text;
        SearchBox.CaretIndex = SearchBox.Text.Length;
    }

    private void FocusRow(int index)
    {
        List.SelectedIndex = index;
        List.ScrollIntoView(List.SelectedItem);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem)?.Focus();
    }

    // ---- Options ----

    private sealed class DriveChoice(FileSearchView view, Drive drive) : Observable
    {
        public string Root => drive.Root;
        public string Name => drive.Name;
        public string Status { get; private set; } = "";

        public bool IsChosen
        {
            get => view._tool.Settings.Drives.Contains(drive.Root, StringComparer.OrdinalIgnoreCase);
            set
            {
                view._tool.Settings.Drives.RemoveAll(d => d.Equals(drive.Root, StringComparison.OrdinalIgnoreCase));
                if (value) view._tool.Settings.Drives.Add(drive.Root);
                view._tool.Save();
                view._tool.ApplyDrives();
                Refresh();
            }
        }

        public void Refresh()
        {
            var session = view._tool.Index.Session(drive.Root);
            var items = Display.Count(session?.Index?.Count ?? 0, "item", "items");
            Status = session switch
            {
                null when drive.IsNetwork => "Not searched. A network drive takes long to scan, and is scanned again each time Essentials starts.",
                null when !drive.IsFixed => "Not searched. While it is, Windows may refuse to eject it.",
                null => "Not searched",
                { State: DriveState.Offline } => "Not connected",
                { State: DriveState.Starting } => "Starting",
                { State: DriveState.Scanning } => $"Scanning, {items} so far",
                { IsScanning: true } => $"{items}, scanning again",
                { IsLive: false } => $"{items}. New files only show up after a scan.",
                _ => $"{items}, up to date",
            };
            Raise(nameof(Status));
        }
    }

    private void OnOptions(object sender, RoutedEventArgs e)
    {
        DriveList.ItemsSource = Drive.All().Select(d => new DriveChoice(this, d)).ToArray();
        ExcludedList.ItemsSource = _tool.Settings.ExcludedFolders.ToArray();
        ShowHidden.IsChecked = _tool.Settings.ShowHidden;
        ShortcutBox.Text = _tool.Settings.Shortcut;
        ShowShortcutNote(null);
        RefreshDriveStatus();
        ShowPage(OptionsPage);
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        ShowPage(SearchPage);
        _model.Run();
    }

    private void RefreshDriveStatus()
    {
        if (DriveList.ItemsSource is DriveChoice[] drives) foreach (var drive in drives) drive.Refresh();
    }

    private void OnRescan(object sender, RoutedEventArgs e)
    {
        foreach (var session in _tool.Index.Sessions) session.Rescan();
    }

    private async void OnRescanFast(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try
        {
            if (await FastScan.RunAsync(_tool, WindowHandle) is { } problem)
                MessageBox.Show(problem, "File Search", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        finally { button.IsEnabled = true; }
    }

    private void OnAddExcluded(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Leave out a folder", Multiselect = true };
        if (dialog.ShowDialog() != true) return;
        foreach (var folder in dialog.FolderNames)
            // Leaving out a whole drive is what the drive's own checkbox is for.
            if (Path.GetPathRoot(folder) != folder && !_tool.Settings.ExcludedFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                _tool.Settings.ExcludedFolders.Add(folder);
        ApplyExcluded();
    }

    private void OnRemoveExcluded(object sender, RoutedEventArgs e)
    {
        _tool.Settings.ExcludedFolders.Remove((string)((Button)sender).Tag);
        ApplyExcluded();
    }

    private void ApplyExcluded()
    {
        ExcludedList.ItemsSource = _tool.Settings.ExcludedFolders.ToArray();
        _tool.Save();
        _tool.ApplyDrives();
    }

    private void OnShowHidden(object sender, RoutedEventArgs e)
    {
        _tool.Settings.ShowHidden = ShowHidden.IsChecked == true;
        _tool.Save();
    }

    private void OnSaveShortcut(object sender, RoutedEventArgs e)
    {
        _tool.SetShortcut(ShortcutBox.Text);
        if (_tool.ShortcutProblem is null) _tool.Save();
        ShortcutBox.Text = _tool.Settings.Shortcut;
        ShowShortcutNote(_tool.Settings.Shortcut.Length == 0 ? "The shortcut is off." : "Saved.");
    }

    private void ShowShortcutNote(string? done)
    {
        ShortcutNote.Text = _tool.ShortcutProblem ?? done ?? "";
        ShortcutNote.SetResourceReference(ForegroundProperty, _tool.ShortcutProblem is null ? "MutedBrush" : "ProblemBrush");
    }
}
