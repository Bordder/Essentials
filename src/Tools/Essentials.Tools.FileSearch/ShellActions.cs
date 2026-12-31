using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace Essentials.Tools.FileSearch;

/// <summary>What the person can do with a result. Each method returns what went wrong, or null.</summary>
internal static class ShellActions
{
    public static string? Open(IReadOnlyList<ResultRow> rows)
    {
        const int many = 10;
        if (rows.Count > many && MessageBox.Show($"Open {rows.Count} things at once?", "File Search", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return null;
        string? problem = null;
        foreach (var row in rows)
        {
            try { Process.Start(new ProcessStartInfo(row.Path) { UseShellExecute = true, WorkingDirectory = row.Folder })?.Dispose(); }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223) { } // the person said no to a Windows question
            catch (Win32Exception error) { problem = Gone(row) ?? $"Could not open {row.Name}: {error.Message}"; }
        }
        return problem;
    }

    public static string? ShowInFolder(ResultRow row)
    {
        if (Gone(row) is { } gone) return gone;
        if (SHParseDisplayName(row.Path, 0, out var item, 0, out _) != 0) return $"Could not show {row.Name}.";
        try { return SHOpenFolderAndSelectItems(item, 0, 0, 0) == 0 ? null : $"Could not show {row.Name}."; }
        finally { Marshal.FreeCoTaskMem(item); }
    }

    public static string? CopyPaths(IReadOnlyList<ResultRow> rows) => ToClipboard(() => Clipboard.SetText(string.Join(Environment.NewLine, rows.Select(r => r.Path))));

    public static string? CopyFiles(IReadOnlyList<ResultRow> rows)
    {
        var files = new StringCollection();
        files.AddRange([.. rows.Select(r => r.Path)]);
        return ToClipboard(() => Clipboard.SetFileDropList(files));
    }

    public static void ShowProperties(ResultRow row, nint window)
    {
        const uint filePath = 2;
        SHObjectProperties(window, filePath, row.Path, null);
    }

    /// <summary>Uses the Recycle Bin. Windows itself warns before anything that can't go there is deleted for good.</summary>
    public static string? Recycle(IReadOnlyList<ResultRow> rows, nint window)
    {
        const uint delete = 3;
        const ushort allowUndo = 0x40, warnBeforeDestroying = 0x4000;
        var operation = new FileOperation
        {
            Window = window,
            Action = delete,
            From = string.Join('\0', rows.Select(r => r.Path)) + "\0\0",
            Flags = allowUndo | warnBeforeDestroying,
        };
        var result = SHFileOperationW(ref operation);
        return result == 0 || operation.Cancelled ? null : "Windows could not move that to the Recycle Bin.";
    }

    private static string? Gone(ResultRow row) => Path.Exists(row.Path) ? null : $"{row.Name} is no longer there.";

    private static string? ToClipboard(Action copy)
    {
        try { copy(); return null; }
        catch (COMException) { return "Another app is using the clipboard. Try again."; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Action;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Cancelled;
        public nint NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHFileOperationW(ref FileOperation operation);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string name, nint context, out nint item, uint attributesIn, out uint attributesOut);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHOpenFolderAndSelectItems(nint folder, uint count, nint items, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool SHObjectProperties(nint window, uint type, string name, string? page);
}
