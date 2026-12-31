using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Essentials.Core;

/// <summary>Creates Windows' own COM objects in a way that is safe when several tools use the same one.</summary>
public static class ComObjects
{
    private const int AnyServer = 0x17;
    private static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046");

    /// <summary>
    /// Do not write <c>new SomeComClass()</c> in a tool. Windows can answer with an object it already gave to
    /// another tool. .NET then reuses that tool's wrapper, and the cast to this tool's class fails.
    /// A wrapper of its own also means that releasing it cannot pull the object away from the other tool.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static T Create<T>(Guid classId) where T : class
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(in classId, 0, AnyServer, in Unknown, out var pointer));
        try { return (T)Marshal.GetUniqueObjectForIUnknown(pointer); }
        finally { Marshal.Release(pointer); }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid classId, nint outer, int context, in Guid interfaceId, out nint result);
}
