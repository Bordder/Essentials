using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

/// <summary>
/// Holds the last few minutes of encoded video and sound for "save what just happened".
/// It lives in temporary files instead of memory, which the game needs more. Windows deletes
/// those files when they are closed, even after a crash.
/// </summary>
public sealed unsafe class PacketStore : IDisposable
{
    private const double ChunkSeconds = 10;

    internal readonly record struct Entry(int Track, long Pts, long Dts, long Duration, bool Key, double Time, Chunk Chunk, long Offset, int Size);

    internal sealed class Chunk(string path, double start)
    {
        private readonly FileStream _file = new(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        private int _users = 1;

        public double Start => start;
        public long Length { get; private set; }

        public long Append(ReadOnlySpan<byte> data)
        {
            var offset = Length;
            RandomAccess.Write(_file.SafeFileHandle, data, offset);
            Length += data.Length;
            return offset;
        }

        public void Read(Span<byte> target, long offset)
        {
            while (target.Length > 0)
            {
                var count = RandomAccess.Read(_file.SafeFileHandle, target, offset);
                if (count == 0) throw new EndOfStreamException();
                target = target[count..];
                offset += count;
            }
        }

        public void Hold() => Interlocked.Increment(ref _users);
        public void Release() { if (Interlocked.Decrement(ref _users) == 0) _file.Dispose(); }
    }

    private readonly string _folder;
    private readonly TrackFormat[] _tracks;
    private readonly Queue<Entry> _entries = new();
    private Chunk? _chunk;

    public PacketStore(string folder, IEnumerable<TrackFormat> tracks, double seconds)
    {
        _folder = Directory.CreateDirectory(folder).FullName;
        _tracks = [.. tracks];
        Seconds = seconds;
    }

    public void Add(int track, AVPacket* packet)
    {
        var time = Ffmpeg.Seconds(packet->pts, _tracks[track].TimeBase);
        var key = (packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0;
        if (_chunk is null || time - _chunk.Start >= ChunkSeconds)
        {
            _chunk?.Release();
            _chunk = new Chunk(Path.Combine(_folder, $"{Guid.NewGuid():N}.replay"), time);
        }
        _chunk.Hold();
        var offset = _chunk.Append(new ReadOnlySpan<byte>(packet->data, packet->size));
        _entries.Enqueue(new Entry(track, packet->pts, packet->dts, packet->duration, key, time, _chunk, offset, packet->size));

        // Two seconds more than asked for, because a clip can only start at a key frame.
        while (_entries.TryPeek(out var oldest) && oldest.Time < time - Seconds - 2) _entries.Dequeue().Chunk.Release();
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
