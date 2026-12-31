using System.Windows;
using System.Windows.Controls;

namespace Essentials.Tools.Clips.Views;

internal static class RenameWindow
{
    /// <summary>Asks for a new name. Null means cancelled.</summary>
    public static string? Ask(Window? owner, string name)
    {
        var box = new TextBox { Text = name, MinWidth = 380, Margin = new Thickness(0, 0, 0, 16) };
        System.Windows.Automation.AutomationProperties.SetName(box, "New name");
        var save = new Button { Content = "Rename", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(10, 0, 0, 0) };
        save.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        cancel.SetResourceReference(FrameworkElement.StyleProperty, "PlainButton");
        var window = new Window
        {
            Title = "Rename clip",
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Children = { box, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { save, cancel } } },
            },
        };
        window.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
        save.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return window.ShowDialog() == true && box.Text.Trim().Length > 0 ? box.Text.Trim() : null;
    }
}
