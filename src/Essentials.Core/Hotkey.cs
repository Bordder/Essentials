using System.Diagnostics.CodeAnalysis;

namespace Essentials.Core;

[Flags]
public enum HotkeyModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

/// <summary>A keyboard shortcut such as "Ctrl+Shift+S", with the Win32 virtual key code.</summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, int VirtualKey)
{
    private static readonly Dictionary<string, int> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["PrintScreen"] = 0x2C, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Escape"] = 0x1B, ["Pause"] = 0x13,
        ["Num0"] = 0x60, ["Num1"] = 0x61, ["Num2"] = 0x62, ["Num3"] = 0x63, ["Num4"] = 0x64,
        ["Num5"] = 0x65, ["Num6"] = 0x66, ["Num7"] = 0x67, ["Num8"] = 0x68, ["Num9"] = 0x69,
        ["NumTimes"] = 0x6A, ["NumPlus"] = 0x6B, ["NumMinus"] = 0x6D, ["NumDot"] = 0x6E, ["NumDivide"] = 0x6F,
    };

    public static bool TryParse([NotNullWhen(true)] string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = HotkeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            var modifier = part.ToUpperInvariant() switch
            {
                "CTRL" => HotkeyModifiers.Ctrl,
                "ALT" => HotkeyModifiers.Alt,
                "SHIFT" => HotkeyModifiers.Shift,
                "WIN" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };
            if (modifier == HotkeyModifiers.None || modifiers.HasFlag(modifier)) return false;
            modifiers |= modifier;
        }

        if (KeyCode(parts[^1]) is not { } key) return false;

        // A bare letter as a system-wide shortcut would stop that letter working everywhere.
        var safeAlone = key == 0x2C || key is >= 0x70 and <= 0x87;
        if (!safeAlone && (modifiers & ~HotkeyModifiers.Shift) == 0) return false;

        hotkey = new Hotkey(modifiers, key);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyName(VirtualKey));
        return string.Join("+", parts);
    }

    private static int? KeyCode(string name)
    {
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
        if (name.Length is 2 or 3 && name[0] is 'F' or 'f' && int.TryParse(name[1..], out var n) && n is >= 1 and <= 24)
            return 0x6F + n;
        return NamedKeys.TryGetValue(name, out var code) ? code : null;
    }

    private static string KeyName(int key)
    {
        if (key is >= 0x70 and <= 0x87) return $"F{key - 0x6F}";
        foreach (var (name, code) in NamedKeys)
            if (code == key) return name;
        // Key codes are only the same as characters for A to Z and 0 to 9. Anything else must not read back as a key.
        return key is >= 'A' and <= 'Z' or >= '0' and <= '9' ? ((char)key).ToString() : $"key {key}";
    }
}
