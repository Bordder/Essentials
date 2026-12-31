using System.Windows;
using System.Windows.Controls;
using Essentials.ImageResizer;

namespace Essentials.Tools.ImageResizer;

/// <summary>The button that starts a run, its progress and its result.</summary>
public partial class RunBar : UserControl
{
    public RunBar() => InitializeComponent();

    private ResizerModel Model => (ResizerModel)DataContext;

    /// <summary>Off for a one-click size, which starts by itself.</summary>
    public bool ShowsStart { set => StartButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    public bool ShowsClose { set => CloseButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    private async void OnStart(object sender, RoutedEventArgs e) => await Model.StartAsync();
    private void OnStop(object sender, RoutedEventArgs e) => Model.Stop();
    private void OnClose(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();

    private void OnShow(object sender, RoutedEventArgs e)
    {
        if (Model.FirstOutput is { } output) Choices.ShowInFolder(output);
    }
}
