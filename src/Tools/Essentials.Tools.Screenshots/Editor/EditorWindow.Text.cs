using System.Windows;

namespace Essentials.Tools.Screenshots;

public partial class EditorWindow
{
    private async void OnCopyText(object sender, RoutedEventArgs e)
    {
        if (!CopyTextButton.IsEnabled) return;
        CopyTextButton.IsEnabled = false;
        try
        {
            ShowMessage("Reading the text...");
            // Read as it looks now, so cropped or blurred text is left out.
            var message = await _text.CopyAsync(Shot.From(FinishedState().Render(_shot)));
            ShowMessage(message.Replace('\n', ' '));
        }
        finally { CopyTextButton.IsEnabled = true; }
    }
}
