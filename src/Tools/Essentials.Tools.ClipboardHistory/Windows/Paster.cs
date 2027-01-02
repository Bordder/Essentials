using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Essentials.Tools.AppLauncher;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>Puts an entry back on the clipboard, and presses Ctrl+V in the window the person came from.</summary>
internal static class Paster
{
    /// <summary>Returns a sentence for the person when it fails, or null.</summary>
    public static string? Copy(Entry entry, byte[]? picture, bool plain)
    {
        var data = new DataObject();
        switch (entry.Kind)
        {
            case EntryKind.Files:
                var there = entry.Files.Where(f => File.Exists(f) || Directory.Exists(f)).ToArray();
                if (there.Length == 0) return entry.Files.Length == 1 ? "That file was moved or deleted." : "Those files were moved or deleted.";
                var list = new System.Collections.Specialized.StringCollection();
                list.AddRange(there);
                data.SetFileDropList(list);
                break;
            case EntryKind.Picture:
                if (picture is null) return "That picture can't be read any more.";
                data.SetImage(BitmapFrame.Create(new MemoryStream(picture), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
                // Browsers and chat apps prefer PNG, which also keeps transparency.
                data.SetData("PNG", new MemoryStream(picture));
                break;
            default:
                data.SetText(entry.Text);
                if (plain) break;
                if (entry.Html is { } html) data.SetData(DataFormats.Html, new MemoryStream(html));
                if (entry.Rtf is { } rtf) data.SetData(DataFormats.Rtf, new MemoryStream(rtf));
                break;
        }
        try
        {
            Clipboard.SetDataObject(data, copy: true);
            return null;
        }
        catch (ExternalException) { return "Another app is using the clipboard. Try again."; }
    }

    /// <summary>
    /// Waits for the window to be in front and presses Ctrl+V. It does nothing when another window is in front, and it
    /// never presses keys while a known anti-cheat runs. Returns false when it did not paste.
    /// </summary>
    public static async Task<bool> PasteInto(nint window)
    {
        if (window == 0 || await Task.Run(ProcessNames.AntiCheatIsRunning)) return false;
        for (var i = 0; Screens.GetForegroundWindow() != window; i++)
        {
            if (i == 25) return false;
            await Task.Delay(20);
        }
        await Task.Delay(40); // the app needs a moment to give its text box the focus back

        var keys = new List<Input>();
        // A Shift that is still down from Shift+Enter would turn this into Ctrl+Shift+V.
        foreach (ushort held in new ushort[] { 0xA0, 0xA1, 0xA4, 0xA5, 0x5B, 0x5C })
            if (GetAsyncKeyState(held) < 0) keys.Add(Key(held, up: true));
        keys.AddRange([Key(0xA2, false), Key(0x56, false), Key(0x56, true), Key(0xA2, true)]);
        if (Screens.GetForegroundWindow() != window) return false;
        return SendInput((uint)keys.Count, [.. keys], Marshal.SizeOf<Input>()) == keys.Count;
    }

    private static Input Key(ushort key, bool up) =>
        new() { Type = 1, Keyboard = new KeyboardInput { Key = key, Scan = (ushort)MapVirtualKey(key, 0), Flags = up ? 2u : 0 } };

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput { public ushort Key, Scan; public uint Flags, Time; public nint Extra; }

    // Windows expects the size of the largest kind of input, which is the mouse's.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public KeyboardInput Keyboard;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static extern uint MapVirtualKey(uint key, uint kind);
}
