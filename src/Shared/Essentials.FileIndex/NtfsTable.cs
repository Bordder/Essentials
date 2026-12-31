using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Essentials.FileIndex;

/// <summary>
/// Reads the master file table of an NTFS drive: one record per file, stored together, so a whole drive
/// takes seconds. It only reads. The stream is the raw drive, and is read in whole clusters because
/// Windows allows nothing smaller. Everything on it is checked before use, since a drive can be damaged.
/// </summary>
public static class NtfsTable
{
    private const uint AttributeStandard = 0x10, AttributeList = 0x20, AttributeName = 0x30, AttributeData = 0x80, AttributeEnd = 0xFFFFFFFF;
    private const int RootRecord = 5, FirstUserRecord = 16, ExtendRecord = 11;
    private const int ReadSize = 4 << 20;

    private readonly record struct Run(long Cluster, long Length);
    private readonly record struct Name(uint Record, uint Parent, int Start, byte Length);

    private struct Record
    {
        public long Size;
        public uint Modified;
        public EntryFlags Flags;
        public bool InUse;
    }

    public static VolumeIndex Read(Stream drive, string root, Action<int>? progress, CancellationToken stop)
    {
        var table = new Table(drive);
        table.Load(progress, stop);
        return table.Build(root, stop);
    }

    private sealed class Table
    {
        private readonly Stream _drive;
        private readonly int _sectorSize;
        private readonly int _clusterSize;
        private readonly int _recordSize;
        private readonly long _firstCluster;
        private readonly List<Name> _names = [];
        private char[] _text = new char[1 << 20];
        private int _textUsed;
        private Record[] _records = [];

        public Table(Stream drive)
        {
            _drive = drive;
            var boot = new byte[4096]; // a whole sector on every drive
            ReadAt(0, boot);
            if (!boot.AsSpan(3, 8).SequenceEqual("NTFS    "u8)) throw new InvalidDataIOException("This drive is not NTFS.");
            _sectorSize = BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(11));
            int clusterSectors = boot[13] <= 128 ? boot[13] : boot[13] >= 244 ? 1 << (256 - boot[13]) : 0;
            _clusterSize = _sectorSize * clusterSectors;
            _firstCluster = BinaryPrimitives.ReadInt64LittleEndian(boot.AsSpan(48));
            var size = (sbyte)boot[64];
            _recordSize = size > 0 ? size * _clusterSize : size >= -16 ? 1 << -size : 0;
            if (_sectorSize is < 512 or > 4096 || !int.IsPow2(_sectorSize) || !int.IsPow2(_clusterSize) || _clusterSize is 0 or > 2 << 20 ||
                !int.IsPow2(_recordSize) || _recordSize is < 512 or > 64 * 1024 || _firstCluster <= 0)
                throw new InvalidDataIOException("The drive's NTFS header makes no sense.");
        }

        // ---- Reading every record ----

        public void Load(Action<int>? progress, CancellationToken stop)
        {
            var runs = TableRuns();
            var records = checked((int)Math.Min(int.MaxValue / 2, runs.Sum(r => r.Length) * _clusterSize / _recordSize));
            _records = new Record[records];

            var buffer = new byte[Math.Max(ReadSize, _clusterSize) + _recordSize];
            var filled = 0;
            var number = 0;
            var stepClusters = Math.Max(1, ReadSize / _clusterSize);
            foreach (var run in runs)
            {
                for (long done = 0; done < run.Length; done += stepClusters)
                {
                    stop.ThrowIfCancellationRequested();
                    var bytes = (int)Math.Min(stepClusters, run.Length - done) * _clusterSize;
                    ReadAt((run.Cluster + done) * _clusterSize, buffer.AsSpan(filled, bytes));
                    filled += bytes;
                    var at = 0;
                    for (; filled - at >= _recordSize && number < records; at += _recordSize) ReadRecord(number++, buffer.AsSpan(at, _recordSize));
                    // With small clusters a record can continue in the next piece.
                    buffer.AsSpan(at, filled - at).CopyTo(buffer);
                    filled -= at;
                    progress?.Invoke(_names.Count);
                }
            }
        }

        /// <summary>Where the table is. Its first record says so, with help from more records when it is in many pieces.</summary>
        private List<Run> TableRuns()
        {
            var record = ReadRecordAt([new Run(_firstCluster, Math.Max(1, _recordSize / _clusterSize))], 0);
            var runs = new List<Run>();
            var parts = new SortedDictionary<long, uint>();
            foreach (var attribute in Attributes(record))
            {
                var data = record.AsSpan(attribute.Start, attribute.Length);
                if (attribute.Type == AttributeData && data[9] == 0) AddRuns(data, runs);
                if (attribute.Type != AttributeList) continue;
                var list = data[8] == 0 ? Resident(data).ToArray() : ReadRuns(data);
                for (var at = 0; at + 26 <= list.Length;)
                {
                    var entry = list.AsSpan(at);
                    var length = BinaryPrimitives.ReadUInt16LittleEndian(entry[4..]);
                    if (length < 26 || length > entry.Length) break;
                    if (BinaryPrimitives.ReadUInt32LittleEndian(entry) == AttributeData && entry[6] == 0)
                        parts[BinaryPrimitives.ReadInt64LittleEndian(entry[8..])] = BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]);
                    at += length;
                }
            }
            // Each part lies in a stretch of the table that the parts before it describe.
            foreach (var part in parts.Values)
            {
                if (part == 0) continue;
                var more = ReadRecordAt(runs, part);
                foreach (var attribute in Attributes(more))
                {
                    var data = more.AsSpan(attribute.Start, attribute.Length);
                    if (attribute.Type == AttributeData && data[9] == 0) AddRuns(data, runs);
                }
            }
            if (runs.Count == 0) throw new InvalidDataIOException("The drive's file table could not be found.");
            return runs;
        }

        private byte[] ReadRecordAt(List<Run> runs, uint number)
        {
            var record = new byte[_recordSize];
            var offset = (long)number * _recordSize;
            for (var filled = 0; filled < _recordSize;)
            {
                var cluster = offset / _clusterSize;
                var found = false;
                foreach (var run in runs)
                {
                    if (cluster >= run.Length) { cluster -= run.Length; continue; }
                    var piece = new byte[_clusterSize];
                    ReadAt((run.Cluster + cluster) * _clusterSize, piece);
                    var within = (int)(offset % _clusterSize);
                    var take = Math.Min(_clusterSize - within, _recordSize - filled);
                    piece.AsSpan(within, take).CopyTo(record.AsSpan(filled));
                    filled += take;
                    offset += take;
                    found = true;
                    break;
                }
                if (!found) throw new InvalidDataIOException("The drive's file table has a gap.");
            }
            if (!Repair(record)) throw new InvalidDataIOException("The drive's file table is damaged.");
            return record;
        }

        private byte[] ReadRuns(ReadOnlySpan<byte> attribute)
        {
            var runs = new List<Run>();
            AddRuns(attribute, runs);
            var size = BinaryPrimitives.ReadInt64LittleEndian(attribute[48..]);
            if (size is < 0 or > 1 << 20) throw new InvalidDataIOException("The drive's file table is damaged.");
            var bytes = new MemoryStream();
            foreach (var run in runs)
                for (long i = 0; i < run.Length && bytes.Length < size; i++)
                {
                    var piece = new byte[_clusterSize];
                    ReadAt((run.Cluster + i) * _clusterSize, piece);
                    bytes.Write(piece);
                }
            return bytes.ToArray()[..(int)Math.Min(size, bytes.Length)];
        }

        private void ReadRecord(int number, Span<byte> record)
        {
            if (!record[..4].SequenceEqual("FILE"u8) || !Repair(record)) return;
            var inUse = (BinaryPrimitives.ReadUInt16LittleEndian(record[22..]) & 1) != 0;
            if (!inUse) return;
            // A file with many names or pieces has extra records, which point back to its first one.
            var owner = BinaryPrimitives.ReadUInt32LittleEndian(record[32..]);
            var first = owner == 0 && BinaryPrimitives.ReadUInt64LittleEndian(record[32..]) == 0;
            if (first) owner = (uint)number;
            if (owner >= _records.Length) return;
            ref var file = ref _records[owner];
            if (first)
            {
                file.InUse = true;
                if ((BinaryPrimitives.ReadUInt16LittleEndian(record[22..]) & 2) != 0) file.Flags |= EntryFlags.Folder;
            }

            foreach (var attribute in Attributes(record))
            {
                var data = record.Slice(attribute.Start, attribute.Length);
                switch (attribute.Type)
                {
                    case AttributeStandard when Resident(data) is { Length: >= 36 } standard:
                        file.Modified = FileTimes.FromFileTime(BinaryPrimitives.ReadInt64LittleEndian(standard[8..]));
                        var attributes = (FileAttributes)BinaryPrimitives.ReadUInt32LittleEndian(standard[32..]);
                        if (attributes.HasFlag(FileAttributes.Hidden)) file.Flags |= EntryFlags.Hidden;
                        if (attributes.HasFlag(FileAttributes.System)) file.Flags |= EntryFlags.System;
                        break;
                    case AttributeName when Resident(data) is { Length: >= 66 } name:
                        AddName(owner, name);
                        break;
                    case AttributeData when data[9] == 0: // the main content, not a named extra stream
                        if (data[8] == 0) file.Size = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
                        else if (data.Length >= 56 && BinaryPrimitives.ReadInt64LittleEndian(data[16..]) == 0)
                            file.Size = Math.Max(0, BinaryPrimitives.ReadInt64LittleEndian(data[48..]));
                        break;
                }
            }
        }

        private void AddName(uint owner, ReadOnlySpan<byte> data)
        {
            const byte dosOnly = 2;
            int length = data[64];
            if (data[65] == dosOnly || length == 0 || 66 + length * 2 > data.Length) return;
            if (_textUsed + length > _text.Length) Array.Resize(ref _text, checked((int)Math.Min(Array.MaxLength, _text.Length * 2L)));
            for (var i = 0; i < length; i++) _text[_textUsed + i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(data[(66 + i * 2)..]);
            _names.Add(new Name(owner, BinaryPrimitives.ReadUInt32LittleEndian(data), _textUsed, (byte)length));
            _textUsed += length;
        }

        // ---- The parts of a record ----

        /// <summary>
        /// NTFS replaces the last two bytes of each 512-byte block with a counter, to notice half-written
        /// records. This puts the real bytes back, or returns false when the counters disagree.
        /// </summary>
        private static bool Repair(Span<byte> record)
        {
            const int block = 512;
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
            int count = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
            if (count != record.Length / block + 1 || offset + count * 2 > record.Length) return false;
            var fixes = record.Slice(offset, count * 2);
            for (var i = 1; i < count; i++)
            {
                var end = record.Slice(i * block - 2, 2);
                if (!end.SequenceEqual(fixes[..2])) return false;
                fixes.Slice(i * 2, 2).CopyTo(end);
            }
            return true;
        }

        private static List<(uint Type, int Start, int Length)> Attributes(ReadOnlySpan<byte> record)
        {
            var result = new List<(uint, int, int)>();
            var used = (int)Math.Min((uint)record.Length, BinaryPrimitives.ReadUInt32LittleEndian(record[24..]));
            for (int at = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]); at + 24 <= used;)
            {
                var type = BinaryPrimitives.ReadUInt32LittleEndian(record[at..]);
                var length = BinaryPrimitives.ReadUInt32LittleEndian(record[(at + 4)..]);
                if (type == AttributeEnd || length < 24 || length > used - at) break;
                result.Add((type, at, (int)length));
                at += (int)length;
            }
            return result;
        }

        private static ReadOnlySpan<byte> Resident(ReadOnlySpan<byte> attribute)
        {
            if (attribute[8] != 0) return default;
            var length = BinaryPrimitives.ReadUInt32LittleEndian(attribute[16..]);
            int start = BinaryPrimitives.ReadUInt16LittleEndian(attribute[20..]);
            return start > attribute.Length || length > attribute.Length - start ? default : attribute.Slice(start, (int)length);
        }

        /// <summary>Reads the list of pieces that a file is stored in. Each piece is relative to the one before.</summary>
        private void AddRuns(ReadOnlySpan<byte> attribute, List<Run> runs)
        {
            if (attribute.Length < 64 || attribute[8] == 0) return;
            long cluster = 0;
            for (int at = BinaryPrimitives.ReadUInt16LittleEndian(attribute[32..]); at < attribute.Length && attribute[at] != 0;)
            {
                int lengthBytes = attribute[at] & 15, offsetBytes = attribute[at] >> 4;
                if (lengthBytes is 0 or > 8 || offsetBytes is 0 or > 8 || at + 1 + lengthBytes + offsetBytes > attribute.Length)
                    throw new InvalidDataIOException("The drive's file table is damaged.");
                var length = Number(attribute.Slice(at + 1, lengthBytes));
                cluster += Number(attribute.Slice(at + 1 + lengthBytes, offsetBytes));
                if (length <= 0 || cluster < 0 || length > int.MaxValue || cluster > long.MaxValue / _clusterSize - int.MaxValue)
                    throw new InvalidDataIOException("The drive's file table is damaged.");
                runs.Add(new Run(cluster, length));
                at += 1 + lengthBytes + offsetBytes;
            }

            static long Number(ReadOnlySpan<byte> bytes)
            {
                long value = (sbyte)bytes[^1];
                for (var i = bytes.Length - 2; i >= 0; i--) value = value << 8 | bytes[i];
                return value;
            }
        }

        private void ReadAt(long position, Span<byte> into)
        {
            _drive.Position = position;
            _drive.ReadExactly(into);
        }

        // ---- Turning records into an index ----

        public VolumeIndex Build(string root, CancellationToken stop)
        {
            // Chain the names by parent record, so folders can be walked from the top down.
            var names = CollectionsMarshal.AsSpan(_names);
            var firstChild = new int[_records.Length];
            var nextSibling = new int[names.Length];
            Array.Fill(firstChild, -1);
            for (var i = names.Length - 1; i >= 0; i--)
            {
                var name = names[i];
                if (name.Parent >= _records.Length || !_records[name.Record].InUse || !_records[name.Parent].Flags.HasFlag(EntryFlags.Folder)) continue;
                if (name.Record < FirstUserRecord || name.Parent == ExtendRecord) continue; // NTFS's own files
                nextSibling[i] = firstChild[name.Parent];
                firstChild[name.Parent] = i;
            }

            var index = new VolumeIndex(root);
            var visited = new bool[_records.Length];
            var queue = new Queue<(uint Record, int Entry)>();
            queue.Enqueue((RootRecord, 0));
            while (queue.TryDequeue(out var folder))
            {
                stop.ThrowIfCancellationRequested();
                if (folder.Record >= visited.Length || visited[folder.Record]) continue; // only a damaged drive has loops
                visited[folder.Record] = true;
                for (var i = firstChild[folder.Record]; i >= 0; i = nextSibling[i])
                {
                    var name = names[i];
                    ref var file = ref _records[name.Record];
                    var entry = index.Add(folder.Entry, _text.AsSpan(name.Start, name.Length), file.Size, file.Modified, file.Flags);
                    if (entry > 0 && file.Flags.HasFlag(EntryFlags.Folder)) queue.Enqueue((name.Record, entry));
                }
            }
            index.Trim();
            return index;
        }
    }
}
