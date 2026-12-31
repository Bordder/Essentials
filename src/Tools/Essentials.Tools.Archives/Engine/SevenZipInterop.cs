using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Essentials.Tools.Archives.Engine;

// The COM-style interfaces that 7z.dll exposes, in the order its headers declare them.
// Callback methods return HRESULTs themselves because 7-Zip gives some of them a meaning.

internal static class Hr
{
    public const int Ok = 0;
    public const int False = 1;
    public const int Abort = unchecked((int)0x80004004);
    public const int Fail = unchecked((int)0x80004005);
    public const int NotImplemented = unchecked((int)0x80004001);
    public const int OutOfMemory = unchecked((int)0x8007000E);
}

internal enum Pid : uint
{
    Path = 3, IsDir = 6, Size = 7, PackSize = 8, Attrib = 9, CTime = 10, MTime = 12, Encrypted = 15, IsAnti = 21, Method = 22,
    IsVolume = 35, SymLink = 54, IsAltStream = 63, ErrorFlags = 71, HardLink = 90, CopyLink = 95,
}

internal enum HandlerPid : uint { Name = 0, ClassId = 1, Extension = 2, Signature = 6, MultiSignature = 7, SignatureOffset = 8 }

/// <summary>A PROPVARIANT, limited to the value types that 7-Zip uses.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct Variant
{
    private const ushort VtI4 = 3, VtBstr = 8, VtBool = 11, VtUi1 = 17, VtUi2 = 18, VtUi4 = 19, VtI8 = 20, VtUi8 = 21, VtFileTime = 64;

    [FieldOffset(0)] private ushort _type;
    [FieldOffset(8)] private nint _pointer;
    [FieldOffset(8)] private long _number;

    public static Variant From(bool value) => new() { _type = VtBool, _number = value ? 0xFFFF : 0 };
    public static Variant From(uint value) => new() { _type = VtUi4, _number = value };
    public static Variant From(long value) => new() { _type = VtUi8, _number = value };
    public static Variant From(string value) => new() { _type = VtBstr, _pointer = Marshal.StringToBSTR(value) };
    public static Variant From(DateTime value) => new() { _type = VtFileTime, _number = value.ToFileTimeUtc() };

    public readonly string? Text => _type == VtBstr && _pointer != 0 ? Marshal.PtrToStringBSTR(_pointer) : null;
    public readonly bool IsTrue => _type == VtBool && (short)_number != 0;

    public readonly byte[]? Bytes
    {
        get
        {
            if (_type != VtBstr || _pointer == 0) return null;
            var bytes = new byte[Marshal.ReadInt32(_pointer, -4)];
            Marshal.Copy(_pointer, bytes, 0, bytes.Length);
            return bytes;
        }
    }

    public readonly long? Number => _type switch
    {
        VtUi1 => (byte)_number,
        VtUi2 => (ushort)_number,
        VtUi4 => (uint)_number,
        VtI4 => (int)_number,
        VtI8 or VtUi8 => _number,
        _ => null,
    };

    public readonly DateTime? Time
    {
        get
        {
            if (_type != VtFileTime || _number <= 0) return null;
            try { return DateTime.FromFileTimeUtc(_number); }
            catch (ArgumentOutOfRangeException) { return null; }
        }
    }

    public void Clear()
    {
        if (_type == VtBstr) Marshal.FreeBSTR(_pointer);
        this = default;
    }
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000300010000")]
internal unsafe partial interface ISequentialInStream
{
    [PreserveSig] int Read(byte* data, uint size, uint* processed);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000300020000")]
internal unsafe partial interface ISequentialOutStream
{
    [PreserveSig] int Write(byte* data, uint size, uint* processed);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000300030000")]
internal unsafe partial interface IInStream : ISequentialInStream
{
    [PreserveSig] int Seek(long offset, uint origin, ulong* position);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000300040000")]
internal unsafe partial interface IOutStream : ISequentialOutStream
{
    [PreserveSig] int Seek(long offset, uint origin, ulong* position);
    [PreserveSig] int SetSize(ulong size);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000300060000")]
internal unsafe partial interface IStreamGetSize
{
    [PreserveSig] int GetSize(ulong* size);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000500100000")]
internal unsafe partial interface ICryptoGetTextPassword
{
    [PreserveSig] int CryptoGetTextPassword(nint* password);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000500110000")]
internal unsafe partial interface ICryptoGetTextPassword2
{
    [PreserveSig] int CryptoGetTextPassword2(int* isDefined, nint* password);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000600030000")]
internal unsafe partial interface ISetProperties
{
    [PreserveSig] int SetProperties(char** names, Variant* values, uint count);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000600100000")]
internal unsafe partial interface IArchiveOpenCallback
{
    [PreserveSig] int SetTotal(ulong* files, ulong* bytes);
    [PreserveSig] int SetCompleted(ulong* files, ulong* bytes);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000600300000")]
internal unsafe partial interface IArchiveOpenVolumeCallback
{
    [PreserveSig] int GetProperty(uint id, Variant* value);
    [PreserveSig] int GetStream(char* name, nint* stream);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000000050000")]
internal unsafe partial interface IProgress7z
{
    [PreserveSig] int SetTotal(ulong total);
    [PreserveSig] int SetCompleted(ulong* completed);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000600200000")]
internal unsafe partial interface IArchiveExtractCallback : IProgress7z
{
    [PreserveSig] int GetStream(uint index, nint* stream, int askMode);
    [PreserveSig] int PrepareOperation(int askMode);
    [PreserveSig] int SetOperationResult(int result);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000600800000")]
internal unsafe partial interface IArchiveUpdateCallback : IProgress7z
{
    [PreserveSig] int GetUpdateItemInfo(uint index, int* newData, int* newProperties, uint* indexInArchive);
    [PreserveSig] int GetProperty(uint index, uint id, Variant* value);
    [PreserveSig] int GetStream(uint index, nint* stream);
    [PreserveSig] int SetOperationResult(int result);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000600600000")]
internal unsafe partial interface IInArchive
{
    [PreserveSig] int Open(IInStream stream, ulong* maxCheckStart, IArchiveOpenCallback callback);
    [PreserveSig] int Close();
    [PreserveSig] int GetNumberOfItems(uint* count);
    [PreserveSig] int GetProperty(uint index, uint id, Variant* value);
    [PreserveSig] int Extract(uint* indices, uint count, int testMode, IArchiveExtractCallback callback);
    [PreserveSig] int GetArchiveProperty(uint id, Variant* value);
}

[GeneratedComInterface, Guid("23170F69-40C1-278A-0000-000600A00000")]
internal unsafe partial interface IOutArchive
{
    [PreserveSig] int UpdateItems(ISequentialOutStream stream, uint count, IArchiveUpdateCallback callback);
    [PreserveSig] int GetFileTimeType(uint* type);
}
