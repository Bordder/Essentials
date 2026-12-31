using System.Runtime.InteropServices;

namespace Essentials.FileIndex;

internal static class Disk
{
    private static readonly nint InvalidHandle = -1;

    /// <summary>What is at a path now, or null when nothing is. The file itself is never opened.</summary>
    public static DiskEntry? Look(string path)
    {
        if (OperatingSystem.IsWindows()) return LookOnWindows(path);
        FileSystemInfo info = new FileInfo(path);
        if (!info.Exists) info = new DirectoryInfo(path);
        if (!info.Exists) return null;
        return new DiskEntry(info.Name, info is FileInfo file ? file.Length : 0, FileTimes.ToSeconds(info.LastWriteTimeUtc), info.Attributes);
    }

    /// <summary>One call that gives the name as it is written on disk, which matters after "a.txt" became "A.txt".</summary>
    private static DiskEntry? LookOnWindows(string path)
    {
        if (path.AsSpan().ContainsAny('*', '?')) return null;
        var full = path.StartsWith(@"\\") ? path : @"\\?\" + path;
        var handle = FindFirstFileExW(full, 1, out var data, 0, 0, 0);
        if (handle == InvalidHandle) return null;
        FindClose(handle);
        return new DiskEntry(data.Name, (long)data.SizeHigh << 32 | data.SizeLow,
            FileTimes.FromFileTime((long)data.ModifiedHigh << 32 | data.ModifiedLow), (FileAttributes)data.Attributes);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FindData
    {
        public uint Attributes;
        public uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, ModifiedLow, ModifiedHigh;
        public uint SizeHigh, SizeLow, Reserved0, Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindFirstFileExW(string path, int level, out FindData data, int search, nint filter, uint flags);

    [DllImport("kernel32.dll")]
    private static extern bool FindClose(nint handle);
}
