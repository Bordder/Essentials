using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

/// <summary>
/// Holds the last few minutes of encoded video and sound for "save what just happened".
/// A usual length stays in memory, because clipping is on all day and would otherwise write hundreds of
/// gigabytes a day to the disk. Only what is longer than that goes to temporary files. Windows deletes
/// those when they are closed, even after a crash.
/// </summary>
public sealed unsafe class PacketStore : IDisposable
{
    private const double FileSeconds = 10;
    private const int SmallestBlock = 64 << 10, LargestBlock = 8 << 20;

    internal readonly record struct Entry(int Track, long Pts, long Dts, long Duration, bool Key, double Time, Chunk Chunk, long Offset, int Size);

    /// <summary>A stretch of packets, freed when the last one in it is no longer needed.</summary>
    internal abstract class Chunk
    {
        private int _users = 1;

        public long Length { get; protected set; }
        public abstract bool HasRoom(int size, double time);
        /// <summary>Returns where the data went.</summary>
        public abstract long Append(ReadOnlySpan<byte> data);
        public abstract void Read(Span<byte> target, long offset);
        protected abstract void Free();

        public void Hold() => Interlocked.Increment(ref _users);
        public void Release() { if (Interlocked.Decrement(ref _users) == 0) Free(); }
    }

    private sealed class MemoryChunk(int size, MemoryUse use) : Chunk
    {
        private readonly byte* _data = Take(size, use);

        private static byte* Take(int size, MemoryUse use)
        {
            var data = (byte*)NativeMemory.Alloc((nuint)size);
            use.Add(size);
            return data;
        }

        public override bool HasRoom(int more, double time) => Length + more <= size;

        public override long Append(ReadOnlySpan<byte> data)
        {
            var offset = Length;
            data.CopyTo(new Span<byte>(_data + offset, (int)(size - offset)));
            Length += data.Length;
            return offset;
        }

        public override void Read(Span<byte> target, long offset) => new ReadOnlySpan<byte>(_data + offset, target.Length).CopyTo(target);

        protected override void Free()
        {
            NativeMemory.Free(_data);
            use.Add(-size);
        }
    }

    private sealed class FileChunk(string path, double start) : Chunk
    {
        private readonly FileStream _file = new(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

        public override bool HasRoom(int more, double time) => time - start < FileSeconds;

        public override long Append(ReadOnlySpan<byte> data)
        {
            var offset = Length;
            RandomAccess.Write(_file.SafeFileHandle, data, offset);
            Length += data.Length;
            return offset;
        }

        public override void Read(Span<byte> target, long offset)
        {
            while (target.Length > 0)
            {
                var count = RandomAccess.Read(_file.SafeFileHandle, target, offset);
                if (count == 0) throw new EndOfStreamException();
                target = target[count..];
                offset += count;
            }
        }

        protected override void Free() => _file.Dispose();
    }

    /// <summary>Memory held now. A clip being saved on another thread gives its part back later.</summary>
    private sealed class MemoryUse
    {
        private long _bytes;
        public long Bytes => Interlocked.Read(ref _bytes);
        public void Add(long bytes) => Interlocked.Add(ref _bytes, bytes);
    }

    /// <summary>A thirty-second part of the PC's memory: 512 MB with 16 GB. The game needs the rest more.</summary>
    public static long UsualMemory { get; } = Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 32, 64L << 20, 512L << 20);

    private readonly MemoryUse _use = new();
    private readonly long _memory;
    private readonly int _block;
    private readonly string _folder;
    private readonly TrackFormat[] _tracks;
    private readonly Queue<Entry> _entries = new();
    private Chunk? _chunk;

    public PacketStore(string folder, IEnumerable<TrackFormat> tracks, double seconds, long? memory = null)
    {
        _memory = memory ?? UsualMemory;
        _block = (int)Math.Clamp(_memory / 16, SmallestBlock, LargestBlock);
        _folder = Directory.CreateDirectory(folder).FullName;
        _tracks = [.. tracks];
        Seconds = seconds;
    }

    public void Add(int track, AVPacket* packet)
    {
        var time = Ffmpeg.Seconds(packet->pts, _tracks[track].TimeBase);
        var key = (packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0;
        if (_chunk?.HasRoom(packet->size, time) != true)
        {
            _chunk?.Release();
            _chunk = null;
            _chunk = NewChunk(packet->size, time);
        }
        _chunk.Hold();
        var offset = _chunk.Append(new ReadOnlySpan<byte>(packet->data, packet->size));
        _entries.Enqueue(new Entry(track, packet->pts, packet->dts, packet->duration, key, time, _chunk, offset, packet->size));

        // Two seconds more than asked for, because a clip can only start at a key frame.
        while (_entries.TryPeek(out var oldest) && oldest.Time < time - Seconds - 2) _entries.Dequeue().Chunk.Release();
    }

    private Chunk NewChunk(int size, double time)
    {
        size = Math.Max(size, _block);
        return _use.Bytes + size <= _memory
            ? new MemoryChunk(size, _use)
            : new FileChunk(Path.Combine(_folder, $"{Guid.NewGuid():N}.replay"), time);
    }

    /// <summary>How much to keep. Set it on the thread that adds packets.</summary>
    public double Seconds { get; set; }

    public long Bytes => _entries.Sum(entry => (long)entry.Size);

    /// <summary>Takes a fixed copy of the last moments. Call it on the thread that adds packets; save it on any thread.</summary>
    public Snapshot? Take(double seconds)
    {
        var all = _entries.ToArray();
        if (all.Length == 0) return null;
        var from = all[^1].Time - seconds;
        var keys = all.Where(e => _tracks[e.Track].IsVideo && e.Key).ToArray();
        if (keys.Length == 0) return null;
        // The last key frame before the start, or the first there is when less was recorded.
        var start = keys.Where(e => e.Time <= from).DefaultIfEmpty(keys[0]).Last().Time;
        var wanted = all.Where(e => e.Time >= start - 0.0005).ToArray();
        foreach (var entry in wanted) entry.Chunk.Hold();
        return new Snapshot(_tracks, wanted, start);
    }

    public void Dispose()
    {
        while (_entries.TryDequeue(out var entry)) entry.Chunk.Release();
        _chunk?.Release();
        _chunk = null;
    }

    public sealed class Snapshot : IDisposable
    {
        private readonly TrackFormat[] _tracks;
        private Entry[] _entries;
        private readonly double _start;

        internal Snapshot(TrackFormat[] tracks, Entry[] entries, double start)
        {
            _tracks = tracks;
            _entries = entries;
            _start = start;
        }

        public double Seconds => _entries.Length == 0 ? 0 : _entries.Max(e => e.Time) - _start;

        public void Save(string path)
        {
            using var writer = new ClipWriter(path, _tracks, survivesCrash: false);
            var packet = ffmpeg.av_packet_alloc();
            try
            {
                foreach (var entry in _entries)
                {
                    Ffmpeg.Check(ffmpeg.av_new_packet(packet, entry.Size), "Out of memory");
                    entry.Chunk.Read(new Span<byte>(packet->data, entry.Size), entry.Offset);
                    var timeBase = _tracks[entry.Track].TimeBase;
                    var shift = (long)Math.Round(_start * timeBase.den / timeBase.num);
                    packet->pts = entry.Pts - shift;
                    packet->dts = entry.Dts - shift;
                    packet->duration = entry.Duration;
                    packet->flags = entry.Key ? ffmpeg.AV_PKT_FLAG_KEY : 0;
                    writer.Write(entry.Track, packet);
                }
                writer.Finish();
            }
            finally
            {
                ffmpeg.av_packet_free(&packet);
            }
        }

        public void Dispose()
        {
            foreach (var entry in _entries) entry.Chunk.Release();
            _entries = [];
        }
    }
}
