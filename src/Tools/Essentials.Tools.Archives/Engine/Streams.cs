using System.Runtime.InteropServices.Marshalling;

namespace Essentials.Tools.Archives.Engine;

/// <summary>Keeps the first real error from a callback, because 7-Zip only passes numbers back.</summary>
internal sealed class CallbackErrors(CancellationToken cancel)
{
    private Exception? _first;

    public CancellationToken Cancel => cancel;

    public int Run(Func<int> action)
    {
        if (cancel.IsCancellationRequested) return Hr.Abort;
        try { return action(); }
        catch (Exception error) { return Fail(error); }
    }

    public int Fail(Exception error)
    {
        Interlocked.CompareExchange(ref _first, error, null);
        return Hr.Fail;
    }

    public void ThrowIfAny()
    {
        cancel.ThrowIfCancellationRequested();
        if (_first is { } error) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }
}

/// <summary>Lets 7-Zip read a .NET stream.</summary>
[GeneratedComClass]
internal sealed unsafe partial class ReadAdapter(Stream stream, CallbackErrors errors) : IInStream, IStreamGetSize
{
    public int Read(byte* data, uint size, uint* processed) => errors.Run(() =>
    {
        var count = stream.Read(new Span<byte>(data, (int)Math.Min(size, int.MaxValue)));
        if (processed != null) *processed = (uint)count;
        return Hr.Ok;
    });

    public int Seek(long offset, uint origin, ulong* position)
    {
        // Damaged archives ask for impossible places. 7-Zip handles the refusal itself.
        try
        {
            var at = stream.Seek(offset, (SeekOrigin)origin);
            if (position != null) *position = (ulong)at;
            return Hr.Ok;
        }
        catch (Exception error) when (error is IOException or ArgumentException) { return Hr.Fail; }
    }

    public int GetSize(ulong* size)
    {
        *size = (ulong)stream.Length;
        return Hr.Ok;
    }
}

/// <summary>
/// A file to compress. 7-Zip opens many at once and never says when it has finished with one, so this lets go
/// of the file at its end and opens it again in the rare case that it is read twice.
/// </summary>
internal sealed class SourceFileStream(string path) : Stream
{
    private FileStream? _file = Open(path);
    private long _position;

    private static FileStream Open(string path)
        => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length { get; } = new FileInfo(path).Length;
    public override long Position { get => _position; set => _position = value; }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty) return 0;
        if (_file is null && _position >= Length) return 0;
        _file ??= Open(path);
        _file.Position = _position;
        var read = _file.Read(buffer);
        _position += read;
        if (read == 0 || _position >= Length) Dispose(true);
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
        => _position = offset + origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => _position, _ => Length };

    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }

    protected override void Dispose(bool disposing)
    {
        _file?.Dispose();
        _file = null;
    }
}

/// <summary>Lets 7-Zip write to a stream that only goes forward, such as a compressor.</summary>
[GeneratedComClass]
internal sealed unsafe partial class ForwardWriteAdapter(Stream stream, CallbackErrors errors) : ISequentialOutStream
{
    public int Write(byte* data, uint size, uint* processed) => errors.Run(() =>
    {
        stream.Write(new ReadOnlySpan<byte>(data, checked((int)size)));
        if (processed != null) *processed = size;
        return Hr.Ok;
    });
}

/// <summary>Lets 7-Zip write to a seekable stream.</summary>
[GeneratedComClass]
internal sealed unsafe partial class WriteAdapter(Stream stream, CallbackErrors errors) : IOutStream
{
    public int Write(byte* data, uint size, uint* processed) => errors.Run(() =>
    {
        stream.Write(new ReadOnlySpan<byte>(data, checked((int)size)));
        if (processed != null) *processed = size;
        return Hr.Ok;
    });

    public int Seek(long offset, uint origin, ulong* position) => errors.Run(() =>
    {
        var at = stream.Seek(offset, (SeekOrigin)origin);
        if (position != null) *position = (ulong)at;
        return Hr.Ok;
    });

    public int SetSize(ulong size) => errors.Run(() =>
    {
        stream.SetLength((long)size);
        return Hr.Ok;
    });
}

/// <summary>
/// Several files that act as one: name.7z.001, name.7z.002 and so on. Reading joins existing parts.
/// Writing starts a new part whenever the current one is full.
/// </summary>
internal sealed class SplitStream : Stream
{
    private readonly List<FileStream> _parts = [];
    private readonly Func<int, string>? _nextPath;
    private readonly long _partSize;
    private long _length;
    private long _position;

    private readonly long[] _starts = [];

    public static SplitStream OpenRead(IReadOnlyList<string> paths) => new(paths);

    public static SplitStream CreateWrite(Func<int, string> pathOfPart, long partSize) => new(pathOfPart, partSize);

    private SplitStream(IReadOnlyList<string> paths)
    {
        _starts = new long[paths.Count];
        try
        {
            for (var i = 0; i < paths.Count; i++)
            {
                _parts.Add(new FileStream(paths[i], FileMode.Open, FileAccess.Read, FileShare.Read));
                _starts[i] = _length;
                _length += _parts[i].Length;
            }
        }
        catch
        {
            Dispose(true);
            throw;
        }
    }

    private SplitStream(Func<int, string> pathOfPart, long partSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(partSize, 1);
        _nextPath = pathOfPart;
        _partSize = partSize;
    }

    public IReadOnlyList<string> Paths => [.. _parts.Select(p => p.Name)];
    public override bool CanRead => _nextPath is null;
    public override bool CanSeek => true;
    public override bool CanWrite => _nextPath is not null;
    public override long Length => _length;
    public override long Position { get => _position; set => Seek(value, SeekOrigin.Begin); }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (_position >= _length || buffer.IsEmpty) return 0;
        var index = Array.BinarySearch(_starts, _position);
        if (index < 0) index = ~index - 1;
        while (index + 1 < _starts.Length && _starts[index + 1] <= _position) index++; // skips empty parts
        var part = _parts[index];
        part.Position = _position - _starts[index];
        var read = part.Read(buffer);
        _position += read;
        return read;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var part = Part((int)(_position / _partSize));
            var within = _position % _partSize;
            var count = (int)Math.Min(buffer.Length, _partSize - within);
            part.Position = within;
            part.Write(buffer[..count]);
            buffer = buffer[count..];
            _position += count;
            _length = Math.Max(_length, _position);
        }
    }

    private FileStream Part(int index)
    {
        while (_parts.Count <= index)
        {
            if (_parts.Count > 0) _parts[^1].SetLength(_partSize);
            _parts.Add(new FileStream(_nextPath!(_parts.Count), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16));
        }
        return _parts[index];
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = offset + origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => _position, _ => _length };
        if (target < 0) throw new IOException("Seek before the start.");
        return _position = target;
    }

    public override void SetLength(long value)
    {
        // Only 7-Zip's final trim lands here, and it never shortens past what was written.
        if (value > _length) throw new NotSupportedException();
        var keep = (int)((value + _partSize - 1) / _partSize);
        for (var i = _parts.Count - 1; i >= keep; i--)
        {
            var path = _parts[i].Name;
            _parts[i].Dispose();
            _parts.RemoveAt(i);
            File.Delete(path);
        }
        if (keep > 0) _parts[keep - 1].SetLength(value - (keep - 1) * _partSize);
        _length = value;
    }

    public override void Flush() => _parts.ForEach(p => p.Flush());

    protected override void Dispose(bool disposing)
    {
        foreach (var part in _parts) part.Dispose();
        base.Dispose(disposing);
    }
}
