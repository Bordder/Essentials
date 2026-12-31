using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Essentials.Tools.VolumeMixer.Apps;

/// <summary>
/// Finds out which program a process is. It asks Windows for the least right there is,
/// PROCESS_QUERY_LIMITED_INFORMATION, which cannot see or touch memory. Do not replace this with
/// Process.MainModule: that opens the process with memory rights, which anti-cheat software watches for.
/// </summary>
internal sealed class AppIdentities
{
    private const uint QueryLimited = 0x1000;

    private readonly Dictionary<uint, AppIdentity> _known = [];

    public AppIdentity Of(uint processId)
    {
        if (_known.TryGetValue(processId, out var known)) return known;
        return _known[processId] = Find(processId);
    }

    /// <summary>Windows reuses process ids, so closed processes must be forgotten.</summary>
    public void KeepOnly(IEnumerable<uint> processIds)
    {
        var alive = processIds.ToHashSet();
        foreach (var id in _known.Keys.Where(id => !alive.Contains(id)).ToArray()) _known.Remove(id);
    }

    private static AppIdentity Find(uint processId)
    {
        var (path, package) = Query(processId);
        var name = Path.GetFileName(path);
        if (path is null || IsWebHelper(name))
        {
            var processes = List();
            // Apps built on WebView2 play sound from Edge's helper. Name the app that started it instead.
            for (var id = processId; IsWebHelper(name) && processes.TryGetValue(id, out var helper);)
            {
                id = helper.Parent;
                if (Query(id) is not { Path: { } parentPath } parent) break;
                (path, package) = parent;
                name = Path.GetFileName(parentPath);
            }
            if (path is null)
            {
                name = processes.TryGetValue(processId, out var process) ? process.Name : $"App {processId}";
                return new AppIdentity($"name:{name}", Path.GetFileNameWithoutExtension(name));
            }
        }
        return new AppIdentity(path, Describe(path), path, package);
    }

    private static bool IsWebHelper(string? name) => string.Equals(name, "msedgewebview2.exe", StringComparison.OrdinalIgnoreCase);

    private static string Describe(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            foreach (var text in new[] { info.FileDescription, info.ProductName })
                if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return Path.GetFileNameWithoutExtension(path);
    }

    private static (string? Path, string? Package) Query(uint processId)
    {
        var process = OpenProcess(QueryLimited, false, processId);
        if (process == 0) return default;
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            if (!QueryFullProcessImageName(process, 0, path, ref size)) return default;
            var package = new StringBuilder(256);
            var length = package.Capacity;
            var packaged = GetApplicationUserModelId(process, ref length, package) == 0;
            return (path.ToString(), packaged ? package.ToString() : null);
        }
        finally { CloseHandle(process); }
    }

    private static Dictionary<uint, (string Name, uint Parent)> List()
    {
        var result = new Dictionary<uint, (string, uint)>();
        var snapshot = CreateToolhelp32Snapshot(2, 0); // The process list only, no modules or memory.
        if (snapshot == -1) return result;
        try
        {
            var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                result[entry.ProcessId] = (entry.Name, entry.ParentId);
        }
        finally { CloseHandle(snapshot); }
        return result;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size;
        public uint Usage;
        public uint ProcessId;
        public nint HeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder path, ref int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(nint process, ref int length, StringBuilder id);

    [DllImport("kernel32.dll")]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")]
    private static extern bool Process32First(nint snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")]
    private static extern bool Process32Next(nint snapshot, ref ProcessEntry entry);
}
