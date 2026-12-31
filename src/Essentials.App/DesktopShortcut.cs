using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Essentials.Core;

namespace Essentials.App;

/// <summary>
/// Puts a shortcut to the app on the desktop. By hand this goes wrong easily: the exe does not run
/// without the files beside it, and a shortcut to the folder only opens the folder.
/// </summary>
public static class DesktopShortcut
{
    private static readonly Guid ShellLink = new("00021401-0000-0000-C000-000000000046");

    private static string Location =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Essentials.lnk");

    /// <summary>Replaces an older Essentials shortcut, which may point at a copy that is gone.</summary>
    public static string Create()
    {
        var exe = Environment.ProcessPath!;
        var path = Location;
        var link = ComObjects.Create<IShellLink>(ShellLink);
        try
        {
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetDescription("Essentials");
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.ReleaseComObject(link); }
        return path;
    }

    /// <summary>For the uninstaller. Leaves a shortcut to some other copy alone.</summary>
    public static void Remove()
    {
        if (!File.Exists(Location)) return;
        var link = ComObjects.Create<IShellLink>(ShellLink);
        try
        {
            ((IPersistFile)link).Load(Location, 0);
            var target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, 0, 0);
            if (!string.Equals(target.ToString(), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return;
        }
        finally { Marshal.ReleaseComObject(link); }
        File.Delete(Location);
    }

    // Method order is the contract, so unused methods stay as placeholders.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint findData, uint flags);
        void GetIDList();
        void SetIDList();
        void GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments();
        void SetArguments();
        void GetHotkey();
        void SetHotkey();
        void GetShowCmd();
        void SetShowCmd();
        void GetIconLocation();
        void SetIconLocation();
        void SetRelativePath();
        void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
