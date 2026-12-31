using System.Runtime.InteropServices;
using Essentials.Core;
using Microsoft.Win32;

namespace Essentials.App;

/// <summary>
/// Right-click entries, handled by this process over COM. Explorer sends the whole selection in one
/// call and starts the app if it is closed. No code of ours is ever loaded into Explorer.
/// </summary>
public sealed class ExplorerMenuService(Action<ToolCommand> run, AppLog log) : IDisposable
{
    public static readonly Guid Handler = new("6E3B5C0D-6C0A-4E0B-9C53-8E0B7A2F41D7");

    private const string Classes = @"Software\Classes\";
    private const string Records = @"Software\Essentials\ExplorerMenu";
    private const int LocalServer = 4;
    private const int MultipleUse = 1;

    private ClassFactory? _factory;
    private uint _cookie;

    private static string Icon => $"\"{Environment.ProcessPath}\",0";
    private static string ServerKey => $@"{Classes}CLSID\{Handler:B}";

    /// <summary>Call on the UI thread, once tools can take commands.</summary>
    public void Start()
    {
        // The app may have moved since the entries were made.
        using (var records = Registry.CurrentUser.OpenSubKey(Records))
            if (records?.ValueCount > 0)
            {
                RegisterServer();
                foreach (var toolId in records.GetValueNames())
                    foreach (var top in records.GetValue(toolId) as string[] ?? []) RepairIcons(Classes + top);
            }

        _factory = new ClassFactory(run, log);
        var result = CoRegisterClassObject(Handler, _factory, LocalServer, MultipleUse, out _cookie);
        if (result < 0) log.Write("app", $"Right-click entries will not work: {Marshal.GetExceptionForHR(result)?.Message}");
    }

    public IExplorerMenu ForTool(string toolId) => new ToolMenu(toolId);

    /// <summary>For the uninstaller. Takes away the entries of every tool.</summary>
    public static void RemoveAll()
    {
        string[] tools;
        using (var records = Registry.CurrentUser.OpenSubKey(Records)) tools = records?.GetValueNames() ?? [];
        foreach (var toolId in tools) new ToolMenu(toolId).Remove();
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Essentials", throwOnMissingSubKey: false);
    }

    private static void RepairIcons(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path, writable: true);
        if (key is null) return;
        if (key.GetValue("Icon") is not null) key.SetValue("Icon", Icon);
        foreach (var child in key.GetSubKeyNames()) RepairIcons($@"{path}\{child}");
    }

    public void Dispose()
    {
        if (_cookie != 0) _ = CoRevokeClassObject(_cookie);
        _cookie = 0;
    }

    private static void RegisterServer()
    {
        using var key = Registry.CurrentUser.CreateSubKey(ServerKey);
        key.SetValue(null, "Essentials right-click menu");
        using var server = key.CreateSubKey("LocalServer32");
        server.SetValue(null, $"\"{Environment.ProcessPath}\" {StartupEntry.TrayArgument}");
    }

    private sealed class ToolMenu(string toolId) : IExplorerMenu
    {
        public bool IsOn
        {
            get
            {
                using var records = Registry.CurrentUser.OpenSubKey(Records);
                return records?.GetValue(toolId) is string[] { Length: > 0 };
            }
        }

        public void Set(string title, params ExplorerMenuItem[] items)
        {
            var values = ExplorerMenuLayout.Build(toolId, title, items, Icon, Handler);
            Delete();
            if (values.Count > 0)
            {
                RegisterServer();
                // Recorded first, so that a failure half way can still be cleaned up.
                using (var records = Registry.CurrentUser.CreateSubKey(Records))
                    records.SetValue(toolId, ExplorerMenuLayout.TopKeys(values).ToArray(), RegistryValueKind.MultiString);
                foreach (var value in values)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(Classes + value.Key);
                    key.SetValue(value.Name, value.Data);
                }
            }
            TellExplorer();
        }

        public void Remove()
        {
            Delete();
            TellExplorer();
        }

        private void Delete()
        {
            using var records = Registry.CurrentUser.OpenSubKey(Records, writable: true);
            if (records?.GetValue(toolId) is not string[] keys) return;
            foreach (var key in keys) Registry.CurrentUser.DeleteSubKeyTree(Classes + key, throwOnMissingSubKey: false);
            records.DeleteValue(toolId, throwOnMissingValue: false);
            if (records.ValueCount == 0) Registry.CurrentUser.DeleteSubKeyTree(ServerKey, throwOnMissingSubKey: false);
        }

        private static void TellExplorer() => SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED
    }

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject([MarshalAs(UnmanagedType.LPStruct)] Guid id,
        [MarshalAs(UnmanagedType.IUnknown)] object factory, int context, int flags, out uint cookie);

    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint cookie);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int change, uint flags, nint first, nint second);
}
