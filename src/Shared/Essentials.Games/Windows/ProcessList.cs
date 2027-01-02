using System.Runtime.InteropServices;
using System.Text;

namespace Essentials.Games.Windows;

internal readonly record struct ProcessFacts(int Id, int Session, DateTime StartedAt);

/// <summary>
/// Reads Windows' own list of processes. No process is ever opened, not even with the smallest right there is, so a game and its
/// anti-cheat have nothing to notice. Do not replace this with Process.StartTime or Process.MainModule: those open the process.
/// </summary>
internal static unsafe class ProcessList
{
    private const int SystemProcessInformation = 5, SystemProcessIdInformation = 88;
    private const int WrongLength = unchecked((int)0xC0000004);

    public static Dictionary<int, ProcessFacts> Read()
    {
        for (var size = 1 << 20; ; size *= 2)
        {
            var buffer = NativeMemory.Alloc((nuint)size);
            try
            {
                var result = NtQuerySystemInformation(SystemProcessInformation, buffer, size, out _);
                if (result == WrongLength && size < 1 << 26) continue;
                if (result < 0) throw new InvalidOperationException($"Windows did not list the programs (0x{result:X8})");

                var found = new Dictionary<int, ProcessFacts>();
                for (var entry = (Entry*)buffer; ; entry = (Entry*)((byte*)entry + entry->Next))
                {
                    var id = (int)entry->Id;
                    if (id > 4) found[id] = new(id, (int)entry->Session, DateTime.FromFileTimeUtc(Math.Max(0, entry->Created)));
                    if (entry->Next == 0) return found;
                }
            }
            finally { NativeMemory.Free(buffer); }
        }
    }

    /// <summary>The program file, such as C:\Games\game.exe, or null when Windows will not say.</summary>
    public static string? PathOf(int process)
    {
        const int characters = 1024;
        var text = stackalloc char[characters];
        var query = new IdQuery { Process = process, Path = new() { MaximumLength = characters * 2, Buffer = text } };
        if (NtQuerySystemInformation(SystemProcessIdInformation, &query, sizeof(IdQuery), out _) < 0) return null;
        return query.Path.Length == 0 ? null : ToDrive(new string(text, 0, query.Path.Length / 2));
    }

    /// <summary>Windows names the disk here, not the drive letter.</summary>
    private static string? ToDrive(string path)
    {
        const string network = @"\Device\Mup\";
        if (path.StartsWith(network, StringComparison.OrdinalIgnoreCase)) return @"\\" + path[network.Length..];
        if (path.StartsWith(@"\??\")) return path[4..];
        var target = new StringBuilder(512);
        foreach (var drive in Environment.GetLogicalDrives())
        {
            var letter = drive.TrimEnd('\\');
            if (QueryDosDevice(letter, target, target.Capacity) == 0) continue;
            var disk = target.ToString();
            if (path.StartsWith(disk + '\\', StringComparison.OrdinalIgnoreCase)) return letter + path[disk.Length..];
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Text
    {
        public ushort Length, MaximumLength;
        public char* Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IdQuery
    {
        public nint Process;
        public Text Path;
    }

    /// <summary>The start of SYSTEM_PROCESS_INFORMATION on 64-bit Windows.</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct Entry
    {
        [FieldOffset(0x00)] public int Next;
        [FieldOffset(0x20)] public long Created;
        [FieldOffset(0x50)] public nint Id;
        [FieldOffset(0x64)] public uint Session;
    }

    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int kind, void* data, int length, out int needed);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int QueryDosDevice(string device, StringBuilder target, int size);
}
