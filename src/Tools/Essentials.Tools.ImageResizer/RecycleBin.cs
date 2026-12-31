using System.IO;
using System.Runtime.InteropServices;

namespace Essentials.Tools.ImageResizer;

internal static class RecycleBin
{
    private const uint Delete = 3;
    // Allow undo, no "are you sure", no progress window, no error box. The last one makes Windows ask before it
    // deletes something for good because it doesn't fit in the bin.
    private const ushort Flags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000;

    /// <summary>Throws when the file can't go to the bin. Network drives and most USB sticks have none.</summary>
    public static void Send(string path)
    {
        var root = Path.GetPathRoot(path);
        if (root is null || root.StartsWith(@"\\") || new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new IOException("This drive has no Recycle Bin.");

        var operation = new Operation { Function = Delete, From = path + "\0\0", Flags = Flags };
        var result = SHFileOperation(ref operation);
        if (result != 0 || operation.Aborted || File.Exists(path)) throw new IOException($"The Recycle Bin refused the file ({result}).");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Operation
    {
        public nint Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref Operation operation);
}
