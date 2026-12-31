using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Essentials.Tools.Archives.Engine;

/// <summary>One archive format that 7z.dll can read.</summary>
internal sealed record Format(string Name, Guid ClassId, string[] Extensions, byte[][] Signatures, int SignatureOffset)
{
    public bool HasSignature(ReadOnlySpan<byte> head)
    {
        foreach (var signature in Signatures)
        {
            if (signature.Length > 0 && head.Length >= SignatureOffset + signature.Length
                && head.Slice(SignatureOffset, signature.Length).SequenceEqual(signature)) return true;
        }
        return false;
    }
}

/// <summary>Loads 7z.dll once and creates its archive objects.</summary>
internal sealed unsafe class SevenZipLibrary
{
    // 7-Zip can also open raw disk images, firmware and more. Those parsers are left off:
    // they are not archives, and every parser is one more thing a hostile file can attack.
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "7z", "zip", "Rar", "Rar5", "tar", "gzip", "bzip2", "xz", "zstd", "lzma", "lzma86", "Z", "Cab", "Iso", "Udf", "Arj", "Lzh",
        "wim", "Cpio", "Rpm", "Ar", "Dmg", "Compound", "Chm", "Xar", "SquashFS", "Nsis",
    };

    private static readonly Lazy<SevenZipLibrary> Loaded = new(() => new SevenZipLibrary(Path.Combine(AppContext.BaseDirectory, "7z.dll")));
    private static readonly StrategyBasedComWrappers Wrappers = new();

    private readonly delegate* unmanaged[Stdcall]<Guid*, Guid*, nint*, int> _create;

    public static SevenZipLibrary Instance => Loaded.Value;

    public IReadOnlyList<Format> Formats { get; }

    private SevenZipLibrary(string path)
    {
        var library = NativeLibrary.Load(path);
        _create = (delegate* unmanaged[Stdcall]<Guid*, Guid*, nint*, int>)NativeLibrary.GetExport(library, "CreateObject");
        var count = (delegate* unmanaged[Stdcall]<uint*, int>)NativeLibrary.GetExport(library, "GetNumberOfFormats");
        var property = (delegate* unmanaged[Stdcall]<uint, uint, Variant*, int>)NativeLibrary.GetExport(library, "GetHandlerProperty2");

        uint total;
        Check(count(&total));
        var formats = new List<Format>();
        for (uint i = 0; i < total; i++)
        {
            var name = Read(i, HandlerPid.Name, v => v.Text) ?? "";
            if (!Allowed.Contains(name)) continue;
            var signature = Read(i, HandlerPid.Signature, v => v.Bytes);
            var many = Read(i, HandlerPid.MultiSignature, v => v.Bytes);
            formats.Add(new Format(name,
                new Guid(Read(i, HandlerPid.ClassId, v => v.Bytes)!),
                (Read(i, HandlerPid.Extension, v => v.Text) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries),
                many is not null ? SplitSignatures(many) : signature is not null ? [signature] : [],
                (int)(Read(i, HandlerPid.SignatureOffset, v => v.Number) ?? 0)));
        }
        Formats = formats;

        T Read<T>(uint index, HandlerPid id, Func<Variant, T> convert)
        {
            Variant value = default;
            Check(property(index, (uint)id, &value));
            try { return convert(value); }
            finally { value.Clear(); }
        }
    }

    public Format this[string name] => Formats.First(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public T Create<T>(Format format) where T : class
    {
        var classId = format.ClassId;
        var interfaceId = typeof(T).GUID;
        nint pointer;
        Check(_create(&classId, &interfaceId, &pointer));
        try { return (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance); }
        finally { Marshal.Release(pointer); }
    }

    /// <summary>Hands one of our objects to 7-Zip, which releases it when done.</summary>
    public static nint Pointer<T>(object instance) where T : class
    {
        var unknown = Wrappers.GetOrCreateComInterfaceForObject(instance, CreateComInterfaceFlags.None);
        try
        {
            var id = typeof(T).GUID;
            Check(Marshal.QueryInterface(unknown, in id, out var pointer));
            return pointer;
        }
        finally { Marshal.Release(unknown); }
    }

    public static void Release(object native) => ((ComObject)native).FinalRelease();

    public static void Check(int result)
    {
        if (result == Hr.OutOfMemory) throw new ArchiveException("There isn't enough free memory for this. A lower compression level needs less.");
        if (result == Hr.NotImplemented) throw new ArchiveException("This archive uses a feature that can't be changed or read here.");
        Marshal.ThrowExceptionForHR(result);
        if (result != 0) throw new ArchiveException("The archive could not be processed.");
    }

    private static byte[][] SplitSignatures(byte[] packed)
    {
        var result = new List<byte[]>();
        for (var i = 0; i < packed.Length && i + 1 + packed[i] <= packed.Length; i += packed[i] + 1)
            result.Add(packed.AsSpan(i + 1, packed[i]).ToArray());
        return [.. result];
    }
}
