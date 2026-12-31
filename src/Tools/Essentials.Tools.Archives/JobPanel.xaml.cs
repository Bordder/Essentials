using System.Windows;
using System.Windows.Controls;

namespace Essentials.Tools.Archives;

public partial class JobPanel : UserControl
{
    public JobPanel() => InitializeComponent();

    public event Action? Cancelled;

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        (DataContext as Job)?.Cancel();
        Cancelled?.Invoke();
    }
}
