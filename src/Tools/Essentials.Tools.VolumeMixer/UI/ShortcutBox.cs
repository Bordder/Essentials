using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Essentials.Core;

namespace Essentials.Tools.VolumeMixer.UI;

/// <summary>A box that records the keys pressed in it. Backspace switches the shortcut off.</summary>
public sealed class ShortcutBox : TextBox
{
    public static readonly DependencyProperty ShortcutProperty = DependencyProperty.Register(
        nameof(Shortcut), typeof(string), typeof(ShortcutBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (box, _) => ((ShortcutBox)box).ShowShortcut()));

    public ShortcutBox()
    {
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        ContextMenu = null;
        ShowShortcut();
    }

    public string Shortcut { get => (string)GetValue(ShortcutProperty); set => SetValue(ShortcutProperty, value); }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        Text = "Press the keys";
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        ShowShortcut();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (key == Key.Tab && (modifiers & ~ModifierKeys.Shift) == 0) return; // Tab still moves on.
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin) return;

        if (modifiers == ModifierKeys.None && key == Key.Escape) { Keyboard.ClearFocus(); return; }
        if (modifiers == ModifierKeys.None && key is Key.Back or Key.Delete) { Accept(""); return; }

        // Hotkey uses the same modifier bits as WPF. Going through text applies its rules for safe shortcuts.
        var text = new Hotkey((HotkeyModifiers)(int)modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString();
        if (Hotkey.TryParse(text, out _)) Accept(text);
        else Text = "Add Ctrl, Alt or Win";
    }

    private void Accept(string shortcut)
    {
        SetCurrentValue(ShortcutProperty, shortcut);
        Keyboard.ClearFocus(); // Recording is over, so the shortcuts work again.
    }

    private void ShowShortcut() => Text = Shortcut.Length == 0 ? "Off" : Shortcut;
}
