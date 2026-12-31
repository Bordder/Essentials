using System.IO;
namespace Essentials.Tools.AppLauncher;

/// <summary>Windows Settings pages and power commands. The page addresses are the ones Microsoft documents.</summary>
public static class BuiltIns
{
    public static IReadOnlyList<LaunchItem> All { get; } =
    [
        Page("Display", "display", "monitor screen resolution scale brightness hdr refresh rate"),
        Page("Graphics settings", "display-advancedgraphics", "gpu preference vrr"),
        Page("Night light", "nightlight", "blue light warm"),
        Page("Sound", "sound", "audio speakers headphones microphone volume"),
        Page("Notifications", "notifications", "alerts do not disturb"),
        Page("Power and sleep", "powersleep", "battery energy plan"),
        Page("Storage", "storagesense", "disk space cleanup"),
        Page("Multitasking", "multitasking", "snap windows desktops"),
        Page("Clipboard", "clipboard", "history copy paste"),
        Page("About this PC", "about", "specs specifications rename version system"),
        Page("Bluetooth", "bluetooth", "devices headset controller pair"),
        Page("Printers and scanners", "printers", "print scan"),
        Page("Mouse", "mousetouchpad", "pointer speed scroll"),
        Page("Typing", "typing", "keyboard autocorrect"),
        Page("Network and internet", "network-status", "ethernet connection ip"),
        Page("Wi-Fi", "network-wifi", "wifi wireless internet"),
        Page("VPN", "network-vpn", "private network"),
        Page("Proxy", "network-proxy", "network"),
        Page("Background", "personalization-background", "wallpaper desktop picture"),
        Page("Colours", "personalization-colors", "colors dark light mode accent theme"),
        Page("Themes", "themes", "personalisation desktop icons"),
        Page("Lock screen", "lockscreen", "sign in picture"),
        Page("Taskbar", "taskbar", "tray corner icons"),
        Page("Start", "personalization-start", "start menu"),
        Page("Fonts", "fonts", "typeface install"),
        Page("Installed apps", "appsfeatures", "uninstall remove programs features"),
        Page("Default apps", "defaultapps", "browser file type association open with"),
        Page("Startup apps", "startupapps", "boot launch sign in autostart"),
        Page("Optional features", "optionalfeatures", "windows components"),
        Page("Game Mode", "gaming-gamemode", "gaming performance"),
        Page("Game Bar", "gaming-gamebar", "xbox gaming"),
        Page("Date and time", "dateandtime", "clock time zone"),
        Page("Language and region", "regionlanguage", "keyboard layout input"),
        Page("Your info", "yourinfo", "account picture"),
        Page("Sign-in options", "signinoptions", "password pin hello fingerprint face"),
        Page("Camera privacy", "privacy-webcam", "webcam permission"),
        Page("Microphone privacy", "privacy-microphone", "mic permission"),
        Page("Windows Security", "windowsdefender", "antivirus defender firewall virus"),
        Page("Windows Update", "windowsupdate", "check for updates patch"),
        Page("Troubleshoot", "troubleshoot", "fix problems"),
        Page("Recovery", "recovery", "reset pc advanced startup bios uefi"),
        Page("Accessibility: text and display", "easeofaccess-display", "text size zoom"),

        Tool("Device Manager", "devmgmt.msc", "drivers hardware"),
        Tool("Disk Management", "diskmgmt.msc", "partition format drive letter"),
        Tool("DirectX Diagnostic Tool", "dxdiag.exe", "graphics gpu info"),
        Tool("Network connections", "ncpa.cpl", "adapter ethernet dns"),
        Tool("About Windows", "winver.exe", "version build winver"),

        Command("Lock", "lock", "Lock this PC", "secure screen"),
        Command("Sleep", "sleep", "Put this PC to sleep", "suspend standby"),
        Command("Sign out", "signout", "Sign out of Windows", "log off logout", confirm: true),
        Command("Restart", "restart", "Restart this PC", "reboot", confirm: true),
        Command("Shut down", "shutdown", "Turn this PC off", "power off shutdown", confirm: true),
    ];

    private static LaunchItem Page(string name, string page, string keywords) =>
        new("setting:" + page, name, "Windows setting", ItemKind.Setting, "ms-settings:" + page) { Keywords = keywords };

    private static LaunchItem Tool(string name, string file, string keywords) =>
        new("tool:" + file, name, "Windows tool", ItemKind.App, Path.Combine(Environment.SystemDirectory, file)) { Keywords = keywords };

    private static LaunchItem Command(string name, string command, string detail, string keywords, bool confirm = false) =>
        new("command:" + command, name, detail, ItemKind.Command, command) { Keywords = keywords, NeedsConfirming = confirm };
}
