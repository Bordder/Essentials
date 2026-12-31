using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Essentials.Tools.Archives;

public partial class ArchivesView : UserControl
{
    private readonly ArchivesModel _model;
    private readonly ArchivesTool _tool;
    private Page _shown;

    public ArchivesView(ArchivesModel model, ArchivesTool tool)
    {
        _model = model;
        _tool = tool;
        InitializeComponent();
        DataContext = model;
        Loaded += (_, _) =>
        {
            model.PropertyChanged += OnModelChanged;
            model.Sources.CollectionChanged += OnSourcesChanged;
            ExplorerSwitch.IsChecked = tool.IsInExplorer;
            Update();
        };
        Unloaded += (_, _) =>
        {
            model.PropertyChanged -= OnModelChanged;
            model.Sources.CollectionChanged -= OnSourcesChanged;
        };
        OnPasswordChanged(this, null);
        Update();
    }

    private static Visibility If(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) => Update();
    private void OnSourcesChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        if (_shown != _model.Page && _model.Page == Page.Browse && !_model.IsBusy)
            Dispatcher.BeginInvoke(() => Files.Focus(), System.Windows.Threading.DispatcherPriority.Input); // so the keys work at once
        if (!_model.IsBusy) _shown = _model.Page;
        HomePage.Visibility = If(_model.Page == Page.Home);
        BrowsePage.Visibility = If(_model.Page == Page.Browse);
        CompressPage.Visibility = If(_model.Page == Page.Compress);
        BusyLayer.Visibility = If(_model.IsBusy);
        Body.IsEnabled = !_model.IsBusy;
        NoticeStrip.Visibility = If(_model.Notice is not null);
        NoticeText.SetResourceReference(TextBlock.ForegroundProperty, _model.NoticeIsProblem ? "ProblemBrush" : "TextBrush");
        NoticeMore.Visibility = If(_model.NoticeDetails.Count > 0);
        NoticeShow.Visibility = If(_model.NoticePath is not null);
        RecentPanel.Visibility = If(_model.Recent.Count > 0);
        FilterHint.Visibility = If(_model.Filter.Length == 0);
        NoRows.Visibility = If(_model.Rows.Count == 0);
        NoSources.Visibility = If(_model.Sources.Count == 0);
        AddButton.Visibility = DeleteButton.Visibility = If(_model.CanChange);
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var count = Files.SelectedItems.Count;
        ExtractButton.Content = count == 0 ? "Extract all" : $"Extract {count:N0} selected";
        DeleteButton.IsEnabled = count > 0;
        RemoveButton.IsEnabled = SourceList.SelectedItems.Count > 0;
    }

    private List<ArchiveRow> Selected => [.. Files.SelectedItems.Cast<ArchiveRow>()];

    // ---- Dropping ----

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var accepts = e.Data.GetDataPresent(DataFormats.FileDrop) && !_model.IsBusy;
        e.Effects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        DropOutline.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, accepts ? "AccentBrush" : "LineBrush");
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropOutline.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "LineBrush");

    private void OnDrop(object sender, DragEventArgs e)
    {
        OnDragLeave(sender, e);
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) _ = _model.Drop(paths);
    }

    // ---- Choosing files ----

    private void OnPickArchive(object sender, RoutedEventArgs e)
    {
        var all = string.Join(';', ArchivesModel.ArchiveEndings.Select(x => "*" + x));
        var dialog = new OpenFileDialog { Title = "Open archive", Filter = $"Archives|{all}|All files|*.*" };
        if (dialog.ShowDialog() == true) _ = _model.OpenArchive(dialog.FileName);
    }

    private static string[] PickFiles()
    {
        var dialog = new OpenFileDialog { Title = "Choose files", Filter = "All files|*.*", Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }

    private static string? PickFolder(string start)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder", InitialDirectory = System.IO.Directory.Exists(start) ? start : "" };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private void OnPickFiles(object sender, RoutedEventArgs e) { if (PickFiles() is { Length: > 0 } files) _model.StartCompress(files); }
    private void OnPickFolder(object sender, RoutedEventArgs e) { if (PickFolder("") is { } folder) _model.StartCompress([folder]); }
    private void OnAddFiles(object sender, RoutedEventArgs e) => _model.AddSources(PickFiles());
    private void OnAddFolder(object sender, RoutedEventArgs e) { if (PickFolder(_model.NewFolder) is { } folder) _model.AddSources([folder]); }
    private void OnPickDestination(object sender, RoutedEventArgs e) => _model.Destination = PickFolder(_model.Destination) ?? _model.Destination;
    private void OnPickNewFolder(object sender, RoutedEventArgs e) => _model.NewFolder = PickFolder(_model.NewFolder) ?? _model.NewFolder;

    // ---- Buttons ----

    private void OnRecent(object sender, RoutedEventArgs e) => _ = _model.OpenArchive((string)((FrameworkElement)sender).DataContext);
    private void OnForget(object sender, RoutedEventArgs e) => _model.ForgetRecent();
    private void OnHome(object sender, RoutedEventArgs e) => _model.GoHome();
    private void OnDismiss(object sender, RoutedEventArgs e) => _model.Say(null);
    private void OnShowResult(object sender, RoutedEventArgs e) { if (_model.NoticePath is { } path) Shell.Show(path); }
    private void OnTest(object sender, RoutedEventArgs e) => _ = _model.Test();
    private void OnExtract(object sender, RoutedEventArgs e) => _ = _model.Extract(Selected);
    private void OnAddToArchive(object sender, RoutedEventArgs e) { if (PickFiles() is { Length: > 0 } files) _ = _model.Add(files); }

    private void OnExplorerSwitch(object sender, RoutedEventArgs e)
    {
        _tool.IsInExplorer = ExplorerSwitch.IsChecked == true;
        ExplorerSwitch.IsChecked = _tool.IsInExplorer;
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        var rows = Selected;
        if (rows.Count == 0 || !_model.CanChange) return;
        var what = rows.Count == 1 ? rows[0].Name : $"{rows.Count:N0} items";
        var answer = MessageBox.Show(Window.GetWindow(this)!, $"Delete {what} from {_model.ArchiveName}? This can't be undone.", "Archives", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK) _ = _model.Delete(rows);
    }

    private async void OnCompress(object sender, RoutedEventArgs e)
    {
        await _model.Compress(NewPassword.Password, RepeatPassword.Password);
        if (!_model.NoticeIsProblem && _model.Notice is not null) NewPassword.Password = RepeatPassword.Password = "";
    }

    private void OnRemoveSources(object sender, RoutedEventArgs e)
    {
        foreach (var path in SourceList.SelectedItems.Cast<string>().ToList()) _model.Sources.Remove(path);
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs? e)
    {
        var any = NewPassword.Password.Length > 0;
        PasswordMore.Visibility = If(any);
        PasswordNone.Visibility = If(!any);
    }

    // ---- The file list ----

    private void OnFilesSelected(object sender, SelectionChangedEventArgs e) => UpdateSelection();
    private void OnSourcesSelected(object sender, SelectionChangedEventArgs e) => UpdateSelection();
    private void OnCrumb(object sender, RoutedEventArgs e) => _model.Open(((ArchivesModel.Crumb)((FrameworkElement)sender).DataContext).Path);

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && ((FrameworkElement)sender).DataContext is ArchiveRow row) _ = _model.OpenRow(row);
        e.Handled = true;
    }

    private void OnSort(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } column }) return;
        _model.Sort(((string)column.Header).TrimEnd(' ', '↑', '↓'));
        foreach (var each in ((GridView)Files.View).Columns)
        {
            var name = ((string)each.Header).TrimEnd(' ', '↑', '↓');
            each.Header = name == _model.SortBy ? $"{name} {(_model.SortDown ? '↓' : '↑')}" : name;
        }
    }

    /// <summary>The name column takes whatever the others leave.</summary>
    private void OnFilesSized(object sender, SizeChangedEventArgs e)
    {
        var columns = ((GridView)Files.View).Columns;
        columns[0].Width = Math.Max(160, Files.ActualWidth - columns.Skip(1).Sum(c => c.Width) - 36);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_model.IsBusy || _model.Page != Page.Browse) return;
        var inText = e.OriginalSource is TextBox;
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) FilterBox.Focus();
        else if (e.Key == Key.Escape && _model.Filter.Length > 0) _model.Filter = "";
        else if (inText) return;
        else if (e.Key == Key.Enter && Files.IsKeyboardFocusWithin && Selected is [var row]) _ = _model.OpenRow(row);
        else if (e.Key == Key.Back) _model.GoUp();
        else if (e.Key == Key.Delete) OnDelete(sender, e);
        else return;
        e.Handled = true;
    }
}
