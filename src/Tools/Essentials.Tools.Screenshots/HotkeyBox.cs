using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Essentials.Core;

namespace Essentials.Tools.Screenshots;

/// <summary>A box that takes the next key combination typed in it. Backspace clears it, Esc leaves it as it was.</summary>
public sealed class HotkeyBox : TextBox
{
    private string _hotkey = "";

    public HotkeyBox()
    {
        // Without this the box would use no theme style, because its type is not exactly TextBox.
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        ContextMenu = null;
        Cursor = Cursors.Hand;
    }

    public event Action<string>? HotkeyChosen;

    public string Hotkey
    {
        get => _hotkey;
        set
        {
            _hotkey = value;
            if (!IsKeyboardFocused) ShowHotkey();
        }
    }

    private void ShowHotkey() => Text = _hotkey.Length == 0 ? "None" : _hotkey;

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        Text = "Press the new keys";
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        ShowHotkey();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift) return;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        if (Keyboard.Modifiers == ModifierKeys.None && key == Key.Escape) Leave();
        else if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Back or Key.Delete) Choose("");
        else TryKey(key);
    }

    /// <summary>Windows only reports Print Screen when it is let go.</summary>
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.Snapshot) return;
        e.Handled = true;
        TryKey(key);
    }

    private void TryKey(Key key)
    {
        var held = Keyboard.Modifiers;
        var modifiers = (held.HasFlag(ModifierKeys.Control) ? HotkeyModifiers.Ctrl : 0) | (held.HasFlag(ModifierKeys.Alt) ? HotkeyModifiers.Alt : 0)
            | (held.HasFlag(ModifierKeys.Shift) ? HotkeyModifiers.Shift : 0) | (held.HasFlag(ModifierKeys.Windows) ? HotkeyModifiers.Win : 0);
        var text = new Hotkey(modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString();
        // Reading it back applies the app's rule against single letters and unknown keys.
        if (Core.Hotkey.TryParse(text, out _)) Choose(text);
        else Text = "Add Ctrl or Alt";
    }

    private void Choose(string text)
    {
        _hotkey = text;
        HotkeyChosen?.Invoke(text);
        Leave();
    }

    private void Leave() => MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
}
