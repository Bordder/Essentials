using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Essentials.FileIndex;

[Flags]
public enum EntryFlags : byte
{
    None = 0,
    Folder = 1,
    Hidden = 2,
    System = 4,
    Deleted = 8,
    /// <summary>Inside a folder that is mostly caches and system files. It ranks lower.</summary>
    Clutter = 16,
}

/// <summary>A place in the drive's change journal. Changes after it are not in the index yet.</summary>
public readonly record struct JournalPosition(ulong JournalId, long NextUsn);

/// <summary>
/// Every name on one drive, kept as plain arrays so a search is a straight run through memory.
/// Entry 0 is the drive itself. A folder always comes before what is in it, which lets one forward
/// pass answer questions about whole subtrees. Folder sizes are kept up to date as entries change.
/// Every public member takes <see cref="Lock"/> itself, except those that say otherwise.
/// </summary>
public sealed class VolumeIndex
{
    public const int MaxNameLength = 255;
    private const uint FileMagic = 0x31494645; // "EFI1"
    private const int HashSize = 32;
    private const int Step = 1 << 20;

    private static readonly string[] ClutterNames =
    [
        "$Recycle.Bin", "System Volume Information", "AppData", "ProgramData", "node_modules", ".git", "WinSxS",
        "Temp", "Cache", "Package Cache", "__pycache__", ".nuget", ".cache",
    ];

    private int[] _parents;
    private int[] _nameStarts;
    private byte[] _nameLengths;
    private long[] _sizes;
    private uint[] _modified;
    private byte[] _flags;
    private char[] _names;
    private int _used;
    private int _namesUsed;
    private int _deleted;
    private bool _needsSweep;

    // Open addressing table from (parent, name) to entry. 0 is a free slot because entry 0 is never looked up.
    private int[] _slots;
    private int _slotsUsed;
    private bool _complete;

    public VolumeIndex(string root) : this(root, 1024, 16 * 1024)
    {
        _slots = new int[TableSize(1024)];
        AppendRaw(-1, root.AsSpan().TrimEnd(Path.DirectorySeparatorChar), 0, 0, (byte)EntryFlags.Folder);
    }

    private VolumeIndex(string root, int entries, int characters)
    {
        Root = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        _parents = new int[entries];
        _nameStarts = new int[entries];
        _nameLengths = new byte[entries];
        _sizes = new long[entries];
        _modified = new uint[entries];
        _flags = new byte[entries];
        _names = new char[characters];
        _slots = [];
    }

    /// <summary>Ends with a separator, such as "C:\".</summary>
    public string Root { get; }

    public ReaderWriterLockSlim Lock { get; } = new(LockRecursionPolicy.SupportsRecursion);

    /// <summary>Files and folders, without the drive itself. Exact after <see cref="Sweep"/>.</summary>
    public int Count => _used - 1 - _deleted;

    /// <summary>Roughly how many bytes of outgrown arrays this index has left for .NET to clean up. It only goes up.</summary>
    internal long Discarded { get; private set; }

    /// <summary>Goes up with every change, so a view knows when to search again.</summary>
    public int Version { get; private set; }

    // ---- Raw access for the search. The caller holds the lock. ----

    internal int Used => _used;
    internal ReadOnlySpan<char> Name(int entry) => _names.AsSpan(_nameStarts[entry], _nameLengths[entry]);
    internal EntryFlags Flags(int entry) => (EntryFlags)_flags[entry];
    internal int Parent(int entry) => _parents[entry];
    internal long Size(int entry) => _sizes[entry];
    internal uint Modified(int entry) => _modified[entry];

    /// <summary>Writes the full path into the buffer and returns its length, or -1 when it does not fit.</summary>
    internal int WritePath(int entry, Span<char> buffer)
    {
        if (entry == 0)
        {
            if (Root.Length > buffer.Length) return -1;
            Root.CopyTo(buffer);
            return Root.Length;
        }
        var length = WritePath(_parents[entry], buffer);
        if (length < 0) return -1;
        var name = Name(entry);
        var separator = _parents[entry] == 0 ? 0 : 1;
        if (length + separator + name.Length > buffer.Length) return -1;
        if (separator == 1) buffer[length++] = Path.DirectorySeparatorChar;
        name.CopyTo(buffer[length..]);
        return length + name.Length;
    }

    // ---- Reading ----

    public string PathOf(int entry)
    {
        // Longer than the longest path that Windows allows. Borrowed, because a search asks for hundreds of paths.
        var buffer = ArrayPool<char>.Shared.Rent(33_000);
        Lock.EnterReadLock();
        try
        {
            var length = WritePath(entry, buffer);
            return length < 0 ? Name(entry).ToString() : new string(buffer, 0, length);
        }
        finally
        {
            Lock.ExitReadLock();
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    public long SizeOf(int entry)
    {
        Lock.EnterReadLock();
        try { return _sizes[entry]; }
        finally { Lock.ExitReadLock(); }
    }

    public EntryFlags FlagsOf(int entry)
    {
        Lock.EnterReadLock();
        try { return Flags(entry); }
        finally { Lock.ExitReadLock(); }
    }

    internal string NameOf(int entry)
    {
        Lock.EnterReadLock();
        try { return Name(entry).ToString(); }
        finally { Lock.ExitReadLock(); }
    }

    /// <summary>What is directly in a folder. It looks at the whole index, so it is not for every keystroke.</summary>
    internal List<(string Name, int Entry)> ChildrenOf(int folder)
    {
        var children = new List<(string, int)>();
        Lock.EnterReadLock();
        try
        {
            for (var entry = folder + 1; entry < _used; entry++)
                if (_parents[entry] == folder && (_flags[entry] & (byte)EntryFlags.Deleted) == 0) children.Add((Name(entry).ToString(), entry));
        }
        finally { Lock.ExitReadLock(); }
        return children;
    }

    /// <summary>The entry for a full path, or -1.</summary>
    public int Find(string path)
    {
        if (!path.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) return path + Path.DirectorySeparatorChar == Root ? 0 : -1;
        Lock.EnterReadLock();
        try
        {
            var entry = 0;
            var rest = path.AsSpan(Root.Length);
            foreach (var range in rest.Split(Path.DirectorySeparatorChar))
            {
                if (rest[range].IsEmpty) continue;
                entry = FindChild(entry, rest[range]);
                if (entry < 0) return -1;
            }
            return entry;
        }
        finally { Lock.ExitReadLock(); }
    }

    /// <summary>The entry with this name in a folder, or -1. The caller holds the lock.</summary>
    internal int FindChild(int parent, ReadOnlySpan<char> name)
    {
        var mask = _slots.Length - 1;
        for (var slot = Hash(parent, name) & mask; _slots[slot] != 0; slot = (slot + 1) & mask)
        {
            var entry = _slots[slot];
            if (_parents[entry] == parent && !Flags(entry).HasFlag(EntryFlags.Deleted) &&
                Name(entry).Equals(name, StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return -1;
    }

    // ---- Changing ----

    /// <summary>Adds a file or folder and returns its entry, or -1 when the name is not usable.</summary>
    public int Add(int parent, ReadOnlySpan<char> name, long size, uint modified, EntryFlags flags)
    {
        if (name.Length is 0 or > MaxNameLength) return -1;
        Lock.EnterWriteLock();
        try
        {
            var isFolder = flags.HasFlag(EntryFlags.Folder);
            if (IsClutter(parent, name, isFolder)) flags |= EntryFlags.Clutter;
            var entry = AppendRaw(parent, name, isFolder ? 0 : size, modified, (byte)flags);
            Insert(entry);
            if (!isFolder) AddToFolders(parent, size);
            Version++;
            return entry;
        }
        finally { Lock.ExitWriteLock(); }
    }

    public void Update(int entry, long size, uint modified, EntryFlags flags)
    {
        const EntryFlags kept = EntryFlags.Clutter | EntryFlags.Folder | EntryFlags.Deleted;
        Lock.EnterWriteLock();
        try
        {
            var isFolder = Flags(entry).HasFlag(EntryFlags.Folder);
            var newFlags = (Flags(entry) & kept) | (flags & ~kept);
            if (_modified[entry] == modified && Flags(entry) == newFlags && (isFolder || _sizes[entry] == size)) return;
            if (!isFolder)
            {
                AddToFolders(_parents[entry], size - _sizes[entry]);
                _sizes[entry] = size;
            }
            _modified[entry] = modified;
            _flags[entry] = (byte)newFlags;
            Version++;
        }
        finally { Lock.ExitWriteLock(); }
    }

    /// <summary>Removes one entry. After removing folders, call <see cref="Sweep"/> to remove what was in them.</summary>
    public void Remove(int entry)
    {
        if (entry <= 0) return;
        Lock.EnterWriteLock();
        try
        {
            if (Flags(entry).HasFlag(EntryFlags.Deleted)) return;
            AddToFolders(_parents[entry], -_sizes[entry]);
            _flags[entry] |= (byte)EntryFlags.Deleted;
            _deleted++;
            _needsSweep |= Flags(entry).HasFlag(EntryFlags.Folder);
            Version++;
        }
        finally { Lock.ExitWriteLock(); }
    }

    /// <summary>Removes what is left inside removed folders, and frees the memory once a quarter of the index is dead.</summary>
    public void Sweep()
    {
        Lock.EnterWriteLock();
        try
        {
            if (_needsSweep)
            {
                for (var entry = 1; entry < _used; entry++)
                {
                    if ((_flags[entry] & (byte)EntryFlags.Deleted) != 0 || (_flags[_parents[entry]] & (byte)EntryFlags.Deleted) == 0) continue;
                    _flags[entry] |= (byte)EntryFlags.Deleted;
                    _deleted++;
                }
                _needsSweep = false;
            }
            if (_deleted > 20_000 && _deleted > _used / 4) Compact();
        }
        finally { Lock.ExitWriteLock(); }
    }

    private bool IsClutter(int parent, ReadOnlySpan<char> name, bool isFolder)
    {
        if ((_flags[parent] & (byte)EntryFlags.Clutter) != 0) return true;
        if (!isFolder) return false;
        if (parent == 0 && name.Equals("Windows", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var clutter in ClutterNames)
            if (name.Equals(clutter, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private void AddToFolders(int folder, long size)
    {
        if (size == 0) return;
        for (; folder >= 0; folder = _parents[folder]) _sizes[folder] += size;
    }

    private int AppendRaw(int parent, ReadOnlySpan<char> name, long size, uint modified, byte flags)
    {
        if (_used == _parents.Length) Resize(Grown(_used));
        if (_namesUsed + name.Length > _names.Length) ResizeNames(Math.Max(Grown(_names.Length), checked(_namesUsed + name.Length)));
        var entry = _used++;
        _parents[entry] = parent;
        _nameStarts[entry] = _namesUsed;
        _nameLengths[entry] = (byte)name.Length;
        _sizes[entry] = size;
        _modified[entry] = modified;
        _flags[entry] = flags;
        name.CopyTo(_names.AsSpan(_namesUsed));
        _namesUsed += name.Length;
        return entry;
    }

    /// <summary>
    /// A complete index grows in small steps, because doubling a large one for one new file would cost a hundred megabytes.
    /// During a scan many more files are coming, and small steps would copy and throw away everything many times over.
    /// </summary>
    private int Grown(int length) => (int)Math.Min(Array.MaxLength, length < 1 << 17 ? length * 2L : length + length / (_complete ? 8L : 2L));

    private static int WithRoom(int length) => (int)Math.Min(Array.MaxLength, length + length / 16L);

    private void Resize(int entries)
    {
        const int bytesEach = 4 + 4 + 1 + 8 + 4 + 1;
        if (entries == _parents.Length) return;
        Discarded += (long)_parents.Length * bytesEach;
        Array.Resize(ref _parents, entries);
        Array.Resize(ref _nameStarts, entries);
        Array.Resize(ref _nameLengths, entries);
        Array.Resize(ref _sizes, entries);
        Array.Resize(ref _modified, entries);
        Array.Resize(ref _flags, entries);
    }

    private void ResizeNames(int characters)
    {
        if (characters == _names.Length) return;
        Discarded += _names.Length * (long)sizeof(char);
        Array.Resize(ref _names, characters);
    }

    private void Compact()
    {
        var map = new int[_used];
        Discarded += _used * (long)sizeof(int);
        var kept = 0;
        var names = 0;
        for (var entry = 0; entry < _used; entry++)
        {
            if ((_flags[entry] & (byte)EntryFlags.Deleted) != 0) continue;
            map[entry] = kept;
            _parents[kept] = entry == 0 ? -1 : map[_parents[entry]];
            // Names were added in entry order, so moving them down never overwrites one that is still needed.
            var length = _nameLengths[entry];
            _names.AsSpan(_nameStarts[entry], length).CopyTo(_names.AsSpan(names));
            _nameStarts[kept] = names;
            _nameLengths[kept] = length;
            names += length;
            _sizes[kept] = _sizes[entry];
            _modified[kept] = _modified[entry];
            _flags[kept] = _flags[entry];
            kept++;
        }
        _used = kept;
        _namesUsed = names;
        _deleted = 0;
        Trim();
        RebuildTable();
        Version++;
    }

    /// <summary>Call when a scan is done. It drops the spare room left by growing.</summary>
    public void Trim()
    {
        Lock.EnterWriteLock();
        try
        {
            Resize(Math.Max(WithRoom(_used), 1024));
            ResizeNames(Math.Max(WithRoom(_namesUsed), 16 * 1024));
            _complete = true;
        }
        finally { Lock.ExitWriteLock(); }
    }

    // ---- The name table ----

    private static int Hash(int parent, ReadOnlySpan<char> name) =>
        string.GetHashCode(name, StringComparison.OrdinalIgnoreCase) ^ unchecked(parent * (int)0x9E3779B1);

    private static int TableSize(int entries) =>
        (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(1024, entries * 3L / 2));

    private void Insert(int entry)
    {
        if (_slotsUsed > _slots.Length / 4 * 3)
        {
            RebuildTable(); // includes this entry
            return;
        }
        InsertRaw(entry);
    }

    private void InsertRaw(int entry)
    {
        var mask = _slots.Length - 1;
        var slot = Hash(_parents[entry], Name(entry)) & mask;
        while (_slots[slot] != 0) slot = (slot + 1) & mask;
        _slots[slot] = entry;
        _slotsUsed++;
    }

    private void RebuildTable()
    {
        var size = TableSize(Math.Max(1024, _used - _deleted + 1));
        if (_slots.Length == size) Array.Clear(_slots);
        else
        {
            Discarded += _slots.Length * (long)sizeof(int);
            _slots = new int[size];
        }
        _slotsUsed = 0;
        for (var entry = 1; entry < _used; entry++)
            if ((_flags[entry] & (byte)EntryFlags.Deleted) == 0) InsertRaw(entry);
    }

    // ---- Saving ----

    /// <summary>Writes the whole index, followed by a SHA-256 so that a damaged file is never trusted.</summary>
    public void Save(Stream stream, JournalPosition journal)
    {
        Lock.EnterWriteLock();
        try { Sweep(); if (_deleted > 0) Compact(); }
        finally { Lock.ExitWriteLock(); }

        Lock.EnterReadLock();
        try
        {
            // Something may have been removed between the two locks. Such entries are saved with their mark.
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var root = Encoding.UTF8.GetBytes(Root);
            Span<byte> header = stackalloc byte[32];
            BinaryPrimitives.WriteUInt32LittleEndian(header, FileMagic);
            BinaryPrimitives.WriteInt32LittleEndian(header[4..], root.Length);
            BinaryPrimitives.WriteInt32LittleEndian(header[8..], _used);
            BinaryPrimitives.WriteInt32LittleEndian(header[12..], _namesUsed);
            BinaryPrimitives.WriteUInt64LittleEndian(header[16..], journal.JournalId);
            BinaryPrimitives.WriteInt64LittleEndian(header[24..], journal.NextUsn);
            Write(header);
            Write(root);
            Write(MemoryMarshal.AsBytes(_parents.AsSpan(0, _used)));
            Write(_nameLengths.AsSpan(0, _used));
            Write(MemoryMarshal.AsBytes(_sizes.AsSpan(0, _used)));
            Write(MemoryMarshal.AsBytes(_modified.AsSpan(0, _used)));
            Write(_flags.AsSpan(0, _used));
            Write(MemoryMarshal.AsBytes(_names.AsSpan(0, _namesUsed)));
            stream.Write(hash.GetHashAndReset());
            stream.Flush();

            void Write(ReadOnlySpan<byte> bytes)
            {
                for (; bytes.Length > 0; bytes = bytes[Math.Min(Step, bytes.Length)..])
                {
                    var part = bytes[..Math.Min(Step, bytes.Length)];
                    hash.AppendData(part);
                    stream.Write(part);
                }
            }
        }
        finally { Lock.ExitReadLock(); }
    }

    /// <summary>Throws an <see cref="IOException"/> when the data is cut short, damaged or from another version.</summary>
    public static VolumeIndex Load(Stream stream, out JournalPosition journal)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> header = stackalloc byte[32];
        Read(header);
        var rootLength = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        var used = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
        var characters = BinaryPrimitives.ReadInt32LittleEndian(header[12..]);
        journal = new JournalPosition(BinaryPrimitives.ReadUInt64LittleEndian(header[16..]), BinaryPrimitives.ReadInt64LittleEndian(header[24..]));
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != FileMagic || rootLength is < 1 or > 4096 ||
            used < 1 || characters < 0 || characters > (long)used * MaxNameLength)
            throw new InvalidDataIOException("This is not a file index.");
        // The lengths are not trusted yet, so check them against the file before asking for the memory.
        if (stream.CanSeek && stream.Length - stream.Position < rootLength + used * 18L + characters * 2L + HashSize)
            throw new EndOfStreamException();

        var root = new byte[rootLength];
        Read(root);
        var index = new VolumeIndex(Encoding.UTF8.GetString(root), Math.Max(WithRoom(used), 1024), Math.Max(WithRoom(characters), 1024)) { _used = used, _namesUsed = characters, _complete = true };
        Read(MemoryMarshal.AsBytes(index._parents.AsSpan(0, used)));
        Read(index._nameLengths.AsSpan(0, used));
        Read(MemoryMarshal.AsBytes(index._sizes.AsSpan(0, used)));
        Read(MemoryMarshal.AsBytes(index._modified.AsSpan(0, used)));
        Read(index._flags.AsSpan(0, used));
        Read(MemoryMarshal.AsBytes(index._names.AsSpan(0, characters)));

        var expected = hash.GetHashAndReset();
        var actual = new byte[HashSize];
        stream.ReadExactly(actual);
        if (!expected.AsSpan().SequenceEqual(actual)) throw new InvalidDataIOException("The file index is damaged.");

        long start = 0;
        for (var entry = 0; entry < used; entry++)
        {
            var parent = index._parents[entry];
            if (entry == 0 ? parent != -1 : parent < 0 || parent >= entry) throw new InvalidDataIOException("The file index is not in order.");
            index._nameStarts[entry] = (int)start;
            start += index._nameLengths[entry];
            if (start > characters) throw new InvalidDataIOException("The file index has names missing.");
            if ((index._flags[entry] & (byte)EntryFlags.Deleted) != 0) index._deleted++;
        }
        index._needsSweep = index._deleted > 0;
        index.RebuildTable();
        return index;

        void Read(Span<byte> bytes)
        {
            // In steps, because a pipe borrows an array as large as the request and .NET then keeps it: 128 MB for the names of a full drive.
            for (; bytes.Length > 0; bytes = bytes[Math.Min(Step, bytes.Length)..])
            {
                var part = bytes[..Math.Min(Step, bytes.Length)];
                stream.ReadExactly(part);
                hash.AppendData(part);
            }
        }
    }
}

/// <summary>Damaged data, as an IOException so that callers handle every load problem in one place.</summary>
public sealed class InvalidDataIOException(string message) : IOException(message);
