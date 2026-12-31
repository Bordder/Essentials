using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Essentials.ImageResizer;
using Microsoft.Win32;

namespace Essentials.Tools.ImageResizer;

/// <summary>Size and save choices, shared by the page and the right-click window.</summary>
public partial class OptionsPanel : UserControl
{
    public OptionsPanel() => InitializeComponent();

    private ResizerModel Model => (ResizerModel)DataContext;

    private void OnRemoveSize(object sender, RoutedEventArgs e) => Model.Remove((SizeChoice)((FrameworkElement)sender).DataContext);

    private void OnSizesKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;
        Model.Remove(Model.Selected);
        e.Handled = true;
    }

    private void OnKeepSize(object sender, RoutedEventArgs e)
    {
        Model.KeepCustom(KeepName.Text);
        KeepName.Clear();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Save resized pictures in" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Model.Folder = dialog.FolderName;
    }
}
