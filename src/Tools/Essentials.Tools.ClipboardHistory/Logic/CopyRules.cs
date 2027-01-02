namespace Essentials.Tools.ClipboardHistory;

/// <summary>Notes that an app can put beside a copy to keep it out of clipboard histories.</summary>
/// <param name="Excluded">ExcludeClipboardContentFromMonitorProcessing is there. Its value does not matter.</param>
/// <param name="CanInclude">The value of CanIncludeInClipboardHistory, or null when it is not there. 0 means no.</param>
/// <param name="ViewerIgnore">"Clipboard Viewer Ignore" is there, the older note that KeePass and others use.</param>
public readonly record struct CopyNotes(bool Excluded, int? CanInclude, bool ViewerIgnore);

/// <summary>Decides what stays out of the history. This runs before anything is read from the clipboard.</summary>
public static class CopyRules
{
    /// <summary>Most of these mark their copies already. The names catch old versions and ones that forget.</summary>
    public static IReadOnlyList<string> PasswordApps { get; } =
    [
        "KeePass", "KeePassXC", "1Password", "Bitwarden", "LastPass", "Dashlane", "NordPass", "ProtonPass", "Proton Pass",
        "Enpass", "keeperpasswordmanager", "RoboForm", "PasswordSafe", "pwsafe", "Buttercup", "StickyPassword",
    ];

    private static readonly string[] Browsers =
        ["chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc", "zen", "librewolf", "waterfox", "chromium", "floorp", "thorium"];

    public static bool MayKeep(CopyNotes notes, string app, IEnumerable<string> ignoredApps) =>
        !notes.Excluded && notes.CanInclude != 0 && !notes.ViewerIgnore
        && !PasswordApps.Concat(ignoredApps).Contains(app, StringComparer.OrdinalIgnoreCase);

    public static bool IsBrowser(string app) => Browsers.Contains(app, StringComparer.OrdinalIgnoreCase);
}
