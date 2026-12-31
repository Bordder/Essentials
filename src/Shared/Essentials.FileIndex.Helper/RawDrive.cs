using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

/// <summary>A drive's raw contents, read-only. FileStream is meant for files and is picky about devices.</summary>
internal sealed class RawDrive : Stream
{
    private const uint GenericRead = 0x80000000, ShareAll = 7, OpenExisting = 3;
    private readonly SafeFileHandle _handle;
    private long _position;

    public RawDrive(char letter)
    {
        _handle = CreateFileW($@"\\.\{letter}:", GenericRead, ShareAll, 0, OpenExisting, 0, 0);
        if (_handle.IsInvalid) throw new Win32Exception();
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _position;
        set
        {
            if (!SetFilePointerEx(_handle, value, out _position, 0)) throw new IOException("Could not move on the drive.", new Win32Exception());
        }
    }

    public override unsafe int Read(Span<byte> buffer)
    {
        fixed (byte* start = buffer)
        {
            if (!ReadFile(_handle, start, buffer.Length, out var read, 0)) throw new IOException("Could not read the drive.", new Win32Exception());
            _position += read;
            return read;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _handle.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFilePointerEx(SafeFileHandle file, long distance, out long position, uint from);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool ReadFile(SafeFileHandle file, byte* buffer, int size, out int read, nint overlapped);
}
