using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Essentials.ImageResizer;
using Microsoft.Win32;

namespace Essentials.Tools.ImageResizer;

public partial class ResizerView : UserControl
{
    private const double NarrowWidth = 600;

    private readonly ResizerModel _model;
    private readonly ImageResizerTool _tool;

    public ResizerView(ResizerModel model, ImageResizerTool tool)
    {
        InitializeComponent();
        (_model, _tool) = (model, tool);
        DataContext = model;
        RightClick.IsChecked = tool.RightClick;
    }

    private void OnRightClickToggled(object sender, RoutedEventArgs e)
    {
        _tool.RightClick = RightClick.IsChecked == true;
        // Shows what really happened if Windows refused.
        RightClick.IsChecked = _tool.RightClick;
    }

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose pictures",
            Multiselect = true,
            Filter = $"Pictures|{string.Join(';', PictureFiles.Extensions.Select(ending => "*" + ending))}",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await _model.AddAsync(dialog.FileNames);
    }

    private void OnClear(object sender, RoutedEventArgs e) => _model.Clear();

    private void OnPicturesKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;
        foreach (var row in Pictures.SelectedItems.Cast<PictureRow>().ToArray()) _model.RemoveFile(row);
        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !_model.IsRunning ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) await _model.AddAsync(paths);
    }

    /// <summary>In a narrow window the options go below the pictures instead of beside them.</summary>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < NarrowWidth;
        SideColumn.Width = new GridLength(narrow ? 0 : 312);
        LowerRow.Height = narrow ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(OptionsSide, narrow ? 0 : 1);
        Grid.SetRow(OptionsSide, narrow ? 1 : 0);
        PicturesSide.Margin = narrow ? new Thickness(0, 0, 0, 16) : new Thickness(0, 0, 20, 0);
    }
}
