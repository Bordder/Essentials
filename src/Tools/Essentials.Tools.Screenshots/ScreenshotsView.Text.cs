using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Essentials.Tools.Screenshots;

public partial class ScreenshotsView
{
    private bool _fillingLanguages;

    private void OnText(object sender, RoutedEventArgs e) => Capture(CaptureKind.Text);

    /// <summary>Asked each time the page opens, because a language can be added to Windows at any moment.</summary>
    private async void LoadLanguages()
    {
        IReadOnlyList<(string Code, string Name)> languages;
        try { languages = await Task.Run(WindowsTextReader.Languages); }
        catch (Exception error)
        {
            _tool.Log("Could not ask Windows for its text readers", error);
            languages = [];
        }

        _fillingLanguages = true;
        LanguageBox.Items.Clear();
        LanguageBox.Items.Add(new ComboBoxItem { Content = "Same as Windows", Tag = "" });
        foreach (var (code, name) in languages) LanguageBox.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        LanguageBox.SelectedItem = LanguageBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _tool.Settings.TextLanguage) ?? LanguageBox.Items[0];
        _fillingLanguages = false;

        LanguageRow.Visibility = languages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        NoReader.Visibility = languages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingLanguages || LanguageBox.SelectedItem is not ComboBoxItem item) return;
        _tool.Settings.TextLanguage = (string)item.Tag;
        _tool.SaveSettings();
    }

    private void OnParagraph(object sender, RoutedEventArgs e)
    {
        _tool.Settings.TextAsParagraph = ParagraphBox.IsChecked == true;
        _tool.SaveSettings();
    }

    private void OnLanguageSettings(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true }); }
        catch (Win32Exception error) { ShowProblem($"Could not open Windows Settings: {error.Message}"); }
    }
}
