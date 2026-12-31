using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Essentials.FileIndex;

/// <summary>The log of changes that Windows keeps on each NTFS drive. It says what happened while the app was closed.</summary>
public interface IChangeJournal
{
    /// <summary>The newest place in the drive's journal, or null when the drive has none.</summary>
    JournalPosition? Current(string root);

    /// <summary>Everything that changed since a position, or null when the journal can't say. Then only a new scan can.</summary>
    IReadOnlyList<Change>? Since(string root, JournalPosition position, CancellationToken stop);
}

/// <summary>
/// Reads the journal without administrator rights, through FSCTL_READ_UNPRIVILEGED_USN_JOURNAL. Microsoft
/// barely documents that call, so every failure here means "can't say", which falls back to a normal scan.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ChangeJournal(Action<string, Exception?> log) : IChangeJournal
{
    private const uint QueryJournal = 0x000900F4, ReadUnprivileged = 0x000903AB;
    private const uint Traverse = 0x20, ReadAttributes = 0x80, ShareAll = 7, OpenExisting = 3, BackupSemantics = 0x02000000;

    /// <summary>With more changes than this, scanning again is about as fast as checking each one.</summary>
    private const int TooMany = 400_000;

    private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);

    public JournalPosition? Current(string root)
    {
        try
        {
            using var drive = Open(root);
            var state = Query(drive);
            return new JournalPosition(state.Id, state.Next);
        }
        catch (Win32Exception error)
        {
            // Asked every minute, so say it once per drive.
            lock (_reported) if (_reported.Add(root)) log($"{root} has no readable change journal", error);
            return null;
        }
    }

    public IReadOnlyList<Change>? Since(string root, JournalPosition position, CancellationToken stop)
    {
        try
        {
            using var drive = Open(root);
            var state = Query(drive);
            if (position.JournalId == 0 || state.Id != position.JournalId || position.NextUsn < state.First || position.NextUsn > state.Next) return null;

            var changes = new Dictionary<(ulong Folder, string Name), bool>();
            var input = new byte[40];
            var output = new byte[256 * 1024];
            var next = position.NextUsn;
            while (next < state.Next)
            {
                stop.ThrowIfCancellationRequested();
                BinaryPrimitives.WriteInt64LittleEndian(input, next);
                BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(8), uint.MaxValue);
                BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(32), state.Id);
                if (!DeviceIoControl(drive, ReadUnprivileged, input, input.Length, output, output.Length, out var bytes, 0)) throw new Win32Exception();
                if (bytes < 8) return null;
                var following = BinaryPrimitives.ReadInt64LittleEndian(output);
                foreach (var record in JournalRecords.Read(output.AsSpan(8, bytes - 8)))
                    changes[(record.Folder, record.Name)] = record.Structural | changes.GetValueOrDefault((record.Folder, record.Name));
                if (changes.Count > TooMany) return null;
                if (following <= next) break;
                next = following;
            }
            return Resolve(drive, root, changes);
        }
        catch (Win32Exception error)
        {
            log($"Could not read what changed on {root}", error);
            return null;
        }
    }

    /// <summary>
    /// Turns folder numbers into paths. A folder that is gone needs nothing: its own removal is in the journal
    /// too, and a folder that moved resolves to where it is now, which is what the index should match.
    /// </summary>
    private static List<Change> Resolve(SafeFileHandle drive, string root, Dictionary<(ulong Folder, string Name), bool> changes)
    {
        var folders = new Dictionary<ulong, string?>();
        var result = new List<Change>(changes.Count);
        foreach (var ((folder, name), structural) in changes)
        {
            if (!folders.TryGetValue(folder, out var path)) folders[folder] = path = PathOf(drive, root, folder);
            if (path is null) continue;
            result.Add(name.Length == 0 ? new Change(path, false, ListFolder: true) : new Change(Path.Join(path, name), structural));
        }
        return result;
    }

    private static string? PathOf(SafeFileHandle drive, string root, ulong id)
    {
        var descriptor = new FileId { Size = 24, Id = id };
        using var folder = OpenFileById(drive, ref descriptor, ReadAttributes, ShareAll, 0, BackupSemantics);
        if (folder.IsInvalid) return null;
        const uint withoutVolumeName = 4;
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandleW(folder, buffer, (uint)buffer.Length, withoutVolumeName);
        if (length > buffer.Length)
        {
            buffer = new char[length];
            length = GetFinalPathNameByHandleW(folder, buffer, (uint)buffer.Length, withoutVolumeName);
        }
        return length == 0 || length > buffer.Length ? null : Path.Join(root, new string(buffer, 0, (int)length).TrimStart('\\'));
    }

    private static SafeFileHandle Open(string root)
    {
        var drive = CreateFileW(root, Traverse | ReadAttributes, ShareAll, 0, OpenExisting, BackupSemantics, 0);
        return drive.IsInvalid ? throw new Win32Exception() : drive;
    }

    private static (ulong Id, long First, long Next) Query(SafeFileHandle drive)
    {
        var output = new byte[80];
        if (!DeviceIoControl(drive, QueryJournal, null, 0, output, output.Length, out var bytes, 0)) throw new Win32Exception();
        if (bytes < 24) throw new Win32Exception(13);
        return (BinaryPrimitives.ReadUInt64LittleEndian(output), BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan(8)),
            BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan(16)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileId { public uint Size; public uint Type; public ulong Id; public ulong Unused; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[] output, int outputSize, out int returned, nint overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenFileById(SafeFileHandle volume, ref FileId id, uint access, uint share, nint security, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint size, uint flags);
}

internal static class JournalRecords
{
    private const uint Created = 0x100, Deleted = 0x200, RenamedFrom = 0x1000, RenamedTo = 0x2000, HardLink = 0x10000, ReparsePoint = 0x100000;

    /// <summary>Takes a buffer of version 2 journal records apart. A record without a name still tells which folder changed.</summary>
    internal static List<(ulong Folder, string Name, bool Structural)> Read(ReadOnlySpan<byte> buffer)
    {
        var records = new List<(ulong, string, bool)>();
        while (buffer.Length >= 60)
        {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
            if (length < 60 || length > buffer.Length) break;
            if (BinaryPrimitives.ReadUInt16LittleEndian(buffer[4..]) == 2)
            {
                var reason = BinaryPrimitives.ReadUInt32LittleEndian(buffer[40..]);
                int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(buffer[56..]), nameStart = BinaryPrimitives.ReadUInt16LittleEndian(buffer[58..]);
                var name = nameStart + nameLength <= length ? MemoryMarshal.Cast<byte, char>(buffer.Slice(nameStart, nameLength)).ToString() : "";
                records.Add((BinaryPrimitives.ReadUInt64LittleEndian(buffer[16..]), name,
                    (reason & (Created | Deleted | RenamedFrom | RenamedTo | HardLink | ReparsePoint)) != 0));
            }
            buffer = buffer[(int)length..];
        }
        return records;
    }
}
