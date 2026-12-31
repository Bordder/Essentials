using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Essentials.Core;

namespace Essentials.Telemetry.Windows;

/// <summary>Shows a shortcut and records a new one when the person presses it. Backspace clears it.</summary>
public sealed class ShortcutBox : TextBox
{
    public ShortcutBox()
    {
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        ToolTip = "Click here and press the keys you want. Backspace removes the shortcut.";
    }

    /// <summary>Gets the new text, or an empty string for no shortcut. Returns false when it is taken.</summary>
    public Func<string, bool>? Chosen { get; set; }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift) return;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;

        if (key is Key.Back && Keyboard.Modifiers == ModifierKeys.None) { Choose(""); return; }

        var modifiers = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= HotkeyModifiers.Ctrl;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= HotkeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) modifiers |= HotkeyModifiers.Win;
        var text = new Hotkey(modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString();
        if (Hotkey.TryParse(text, out _)) Choose(text);
        else ToolTip = "Add Ctrl or Alt, or use a function key.";
    }

    private void Choose(string text)
    {
        var before = Text;
        Text = text.Length == 0 ? "None" : text;
        if (Chosen?.Invoke(text) != false) return;
        Text = before;
        MessageBox.Show(Window.GetWindow(this)!, $"{text} is already used by Windows or another program.", "Essentials", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
