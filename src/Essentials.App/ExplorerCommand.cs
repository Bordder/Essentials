using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Essentials.Core;

namespace Essentials.App;

// The COM side of the right-click entries. Method order and ids come from shobjidl_core.h.

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class ClassFactory(Action<ToolCommand> run, AppLog log) : IClassFactory
{
    private const int NoAggregation = unchecked((int)0x80040110);

    public int CreateInstance(nint outer, ref Guid id, out nint result)
    {
        result = 0;
        if (outer != 0) return NoAggregation;
        var unknown = Marshal.GetIUnknownForObject(new ExplorerCommand(run, log));
        try { return Marshal.QueryInterface(unknown, in id, out result); }
        finally { Marshal.Release(unknown); }
    }

    public int LockServer(bool locked) => 0;
}

/// <summary>One click on a right-click entry. Explorer makes a new one each time.</summary>
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class ExplorerCommand(Action<ToolCommand> run, AppLog log) : IExecuteCommand, IObjectWithSelection, IInitializeCommand
{
    private const uint FileSystemPath = 0x80058000;
    private const int Failed = unchecked((int)0x80004005);

    private string? _verb;
    private IShellItemArray? _selection;

    public int Initialize(string? commandName, nint properties)
    {
        _verb = commandName;
        return 0;
    }

    public int SetSelection(IShellItemArray? selection)
    {
        _selection = selection;
        return 0;
    }

    public int GetSelection(ref Guid id, out nint result)
    {
        result = 0;
        if (_selection is null) return Failed;
        var unknown = Marshal.GetIUnknownForObject(_selection);
        try { return Marshal.QueryInterface(unknown, in id, out result); }
        finally { Marshal.Release(unknown); }
    }

    public int Execute()
    {
        try
        {
            if (!ExplorerMenuLayout.TryReadVerb(_verb, out var toolId, out var action))
            {
                log.Write("app", $"Explorer sent an unknown entry: {_verb}");
                return Failed;
            }
            run(new ToolCommand(toolId, action, [.. Paths()]));
            return 0;
        }
        catch (Exception error)
        {
            log.Write("app", $"The right-click entry {_verb} failed", error);
            return Failed;
        }
    }

    public int SetKeyState(uint keys) => 0;
    public int SetParameters(string? parameters) => 0;
    public int SetPosition(Point position) => 0;
    public int SetShowWindow(int show) => 0;
    public int SetNoShowUI(bool noUi) => 0;
    public int SetDirectory(string? directory) => 0;

    private IEnumerable<string> Paths()
    {
        if (_selection is null || _selection.GetCount(out var count) < 0) yield break;
        for (uint i = 0; i < count; i++)
        {
            if (_selection.GetItemAt(i, out var item) < 0) continue;
            // Things without a real path, such as files inside a ZIP folder, are skipped.
            if (item.GetDisplayName(FileSystemPath, out var path) >= 0 && path is not null) yield return path;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }
}

[ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, ref Guid id, out nint result);
    [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool locked);
}

[ComImport, Guid("7F9185B0-CB92-43C5-80A9-92277A4F7B54"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IExecuteCommand
{
    [PreserveSig] int SetKeyState(uint keys);
    [PreserveSig] int SetParameters([MarshalAs(UnmanagedType.LPWStr)] string? parameters);
    [PreserveSig] int SetPosition(ExplorerCommand.Point position);
    [PreserveSig] int SetShowWindow(int show);
    [PreserveSig] int SetNoShowUI([MarshalAs(UnmanagedType.Bool)] bool noUi);
    [PreserveSig] int SetDirectory([MarshalAs(UnmanagedType.LPWStr)] string? directory);
    [PreserveSig] int Execute();
}

[ComImport, Guid("1C9CD5BB-98E9-4491-A60F-31AACC72B83C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IObjectWithSelection
{
    [PreserveSig] int SetSelection(IShellItemArray? selection);
    [PreserveSig] int GetSelection(ref Guid id, out nint result);
}

[ComImport, Guid("85075ACF-231F-40EA-9610-D26B7B58F638"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IInitializeCommand
{
    [PreserveSig] int Initialize([MarshalAs(UnmanagedType.LPWStr)] string? commandName, nint properties);
}

[ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItemArray
{
    [PreserveSig] int BindToHandler(IBindCtx? context, ref Guid handler, ref Guid id, out nint result);
    [PreserveSig] int GetPropertyStore(int flags, ref Guid id, out nint result);
    [PreserveSig] int GetPropertyDescriptionList(nint key, ref Guid id, out nint result);
    [PreserveSig] int GetAttributes(int flags, uint mask, out uint attributes);
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetItemAt(uint index, out IShellItem item);
    [PreserveSig] int EnumItems(out nint items);
}

[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItem
{
    [PreserveSig] int BindToHandler(IBindCtx? context, ref Guid handler, ref Guid id, out nint result);
    [PreserveSig] int GetParent(out IShellItem parent);
    [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    [PreserveSig] int GetAttributes(uint mask, out uint attributes);
    [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
}
