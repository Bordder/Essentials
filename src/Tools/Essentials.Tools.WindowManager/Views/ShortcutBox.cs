using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Essentials.Core;

namespace Essentials.Tools.WindowManager.Views;

/// <summary>
/// A box that takes the keys you press as a shortcut, after a click, Enter or Space. It does not record just because
/// it has focus, since tabbing past it would then change the shortcut.
/// </summary>
public sealed class ShortcutBox : TextBox
{
    private string _shortcut = "";

    public ShortcutBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        ContextMenu = null;
        Cursor = Cursors.Hand;
        InputMethod.SetIsInputMethodEnabled(this, false);
        AutomationProperties.SetHelpText(this, "Press Enter, then the keys for the shortcut. Backspace turns it off.");
        ShowShortcut();
    }

    public string Shortcut
    {
        get => _shortcut;
        set { _shortcut = value; ShowShortcut(); }
    }

    public bool IsRecording { get; private set; }

    /// <summary>The box started or stopped waiting for keys.</summary>
    public event Action<ShortcutBox>? RecordingChanged;

    /// <summary>The person pressed a new shortcut, or turned it off.</summary>
    public event Action<ShortcutBox>? ShortcutPressed;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        Record(true);
        e.Handled = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };
        var held = Keyboard.Modifiers;
        if (!IsRecording)
        {
            if (held != ModifierKeys.None || key is not (Key.Enter or Key.Space)) { base.OnPreviewKeyDown(e); return; }
            e.Handled = true;
            Record(true);
            return;
        }
        if (key == Key.Tab && (held & ~ModifierKeys.Shift) == 0) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        if (held == ModifierKeys.None && key == Key.Escape) { Record(false); return; }
        if (held == ModifierKeys.None && key is (Key.Back or Key.Delete)) { Set(""); return; }

        var modifiers = HotkeyModifiers.None;
        if (held.HasFlag(ModifierKeys.Control)) modifiers |= HotkeyModifiers.Ctrl;
        if (held.HasFlag(ModifierKeys.Alt)) modifiers |= HotkeyModifiers.Alt;
        if (held.HasFlag(ModifierKeys.Shift)) modifiers |= HotkeyModifiers.Shift;
        if (held.HasFlag(ModifierKeys.Windows)) modifiers |= HotkeyModifiers.Win;
        var pressed = new Hotkey(modifiers, KeyInterop.VirtualKeyFromKey(key));
        // Going through text and back leaves out keys that can't be saved, and single letters.
        if (Hotkey.TryParse(pressed.ToString(), out var valid) && valid == pressed) Set(pressed.ToString());
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Record(false);
    }

    private void Record(bool recording)
    {
        if (recording == IsRecording) return;
        IsRecording = recording;
        ShowShortcut();
        RecordingChanged?.Invoke(this);
    }

    private void Set(string shortcut)
    {
        _shortcut = shortcut;
        Record(false);
        ShortcutPressed?.Invoke(this);
    }

    private void ShowShortcut() => Text = IsRecording ? "Press the keys" : _shortcut.Length > 0 ? _shortcut : "None";
}
