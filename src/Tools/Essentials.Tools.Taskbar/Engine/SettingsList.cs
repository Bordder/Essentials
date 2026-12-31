namespace Essentials.Tools.Taskbar;

/// <summary>
/// Every setting on the page. All of them are values that Windows' own Settings app writes or that Explorer reads by
/// itself. Left out on purpose: TaskbarDa (Widgets), which Windows guards with a driver against exactly this, and
/// anything under Policies, which needs administrator rights.
/// </summary>
public static class SettingsList
{
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string StartPath = @"Software\Microsoft\Windows\CurrentVersion\Start";
    private const string Colours = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private const string AnyWindows = "Any Windows";
    private const string Needs11 = "Windows 11";
    private const string Needs10 = "Windows 10 only";
    private const string NeedsSeptember = "Windows 11 with the September 2026 update";
    private const string NeedsNewStart = "Windows 11 with the newer Start menu (late 2025)";

    private static readonly Choice[] OnOff = [new("On", 1), new("Off", 0)];
    private static readonly Choice[] OnOffReversed = [new("On", 0), new("Off", 1)];
    private static readonly Choice[] Combine = [new("Always", 0), new("When the taskbar is full", 1), new("Never", 2)];

    public static IReadOnlyList<Setting> All { get; } =
    [
        // ---- Taskbar ----
        Bar("position", "Place and size", "Position", "The search box only fits at the top and bottom.",
            "TaskbarLocation", [new("Bottom", 3), new("Top", 1), new("Left", 0), new("Right", 2)], 3, September, NeedsSeptember),
        Bar("size", "Place and size", "Size", "Small lowers the bar and its icons. Works at the top and bottom.",
            "TaskbarSize", [new("Normal", 0), new("Small", 1)], 0, September, NeedsSeptember),
        Bar("small-icons-10", "Place and size", "Small taskbar buttons", "Lowers the bar and its icons.",
            "TaskbarSmallIcons", OnOff, 0, Is10, Needs10),
        Bar("button-size", "Place and size", "Smaller app buttons", "Shrinks the icons but keeps the bar's height.",
            "IconSizePreference", [new("When the taskbar is full", 2), new("Always", 0), new("Never", 1)], 2,
            v => v.Has24H2Update(4484), "Windows 11 24H2 with a mid-2025 update"),
        Bar("alignment", "Place and size", "Icon alignment", "Where Start and your apps sit on the bar.",
            "TaskbarAl", [new("Centre", 1), new("Left", 0)], 1, Is11, Needs11),
        new("auto-hide", Page.Taskbar, "Place and size", "Hide the taskbar when it is not in use",
            "Windows may ignore this unless the bar is at the bottom.", SettingKey.AutoHide, OnOff, 0, Any, AnyWindows),

        Colour("dark", "Bar and Start colour", "Changes Windows itself, not your apps.",
            "SystemUsesLightTheme", [new("Dark", 0), new("Light", 1)], 1),
        Colour("accent", "Use my accent colour on the bar and Start", "Needs the dark setting above. Pick the colour itself in Windows' colour settings.",
            "ColorPrevalence", OnOff, 0),
        Colour("transparency", "Frosted glass effect", "Windows' own slight see-through look. Off gives a solid bar.",
            "EnableTransparency", OnOff, 1),
        Bar("clear-10", "Colour", "Extra clear taskbar", "Goes further than the frosted glass effect, which must be on.",
            "TaskbarAcrylicOpacity", [new("On", 0), new("Off", 255)], 255, Is10, Needs10),
        new("fade", Page.Taskbar, "Colour", "Fade the whole taskbar",
            "Experimental. Fades the icons too, and works only while Essentials is running.", SettingKey.Fade,
            [new("Solid", 100), new("90%", 90), new("80%", 80), new("70%", 70), new("60%", 60), new("50%", 50)], 100, Any, AnyWindows),

        new("search", Page.Taskbar, "Buttons", "Search", "How search shows on the bar.",
            new(@"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode"),
            [new("Hidden", 0), new("Icon", 1), new("Icon and label", 3), new("Search box", 2)], 2, Is11, Needs11),
        new("search-10", Page.Taskbar, "Buttons", "Search", "How search shows on the bar.",
            new(@"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode"),
            [new("Hidden", 0), new("Icon", 1), new("Search box", 2)], 2, Is10, Needs10),
        Bar("task-view", "Buttons", "Task view button", "Shows your open windows and desktops.", "ShowTaskViewButton", OnOff, 1, Any, AnyWindows),
        Bar("combine", "Buttons", "Combine windows of the same app", "Never shows a labelled button for each window.",
            "TaskbarGlomLevel", Combine, 0, v => !v.Is11 || v.Build >= 22631, "Windows 11 23H2 or later"),
        Bar("last-active", "Buttons", "Click goes to the last window I used", "Skips the row of previews when an app has several windows. Restart the taskbar to see it.",
            "LastActiveClick", OnOff, 0, Any, AnyWindows),
        new("end-task", Page.Taskbar, "Buttons", "End task in the right-click menu", "Closes a frozen app without Task Manager.",
            new(Advanced + @"\TaskbarDeveloperSettings", "TaskbarEndTask"), OnOff, 0, v => v.Build >= 22631, "Windows 11 23H2 or later"),
        Bar("badges", "Buttons", "Unread badges on apps", "The small counters on icons.", "TaskbarBadges", OnOff, 1, Any, AnyWindows),
        Bar("flashing", "Buttons", "Let apps flash for attention", "Off keeps the bar still.", "TaskbarFlashing", OnOff, 1, Is11, Needs11),
        Bar("share-window", "Buttons", "Share a window from the taskbar", "Used by Teams and similar apps in calls.", "TaskbarSn", OnOff, 1, Is11, Needs11),

        Bar("seconds", "Clock and corner", "Seconds on the clock", "Uses slightly more power.", "ShowSecondsInSystemClock", OnOff, 0,
            v => !v.Is11 || v.Build >= 22621, "Windows 11 22H2 or later"),
        Bar("show-desktop", "Clock and corner", "Show desktop in the far corner", "Click the very end of the bar to clear the screen.",
            "TaskbarSd", OnOff, 1, Is11, Needs11),

        Bar("all-displays", "More than one screen", "Taskbar on every screen", "Off keeps it on the main screen only.",
            "MMTaskbarEnabled", OnOff, 1, Any, AnyWindows),
        Bar("display-apps", "More than one screen", "Show app buttons on", "Which bar gets a window's button.",
            "MMTaskbarMode", [new("All taskbars", 0), new("Main bar and the window's screen", 1), new("The window's screen", 2)], 0, Any, AnyWindows),
        Bar("display-combine", "More than one screen", "Combine windows on other screens", "The same choice as above, for the other bars.",
            "MMTaskbarGlomLevel", Combine, 0, v => !v.Is11 || v.Build >= 22631, "Windows 11 23H2 or later"),

        // ---- Start ----
        Menu("start-size", "Layout", "Size", "Automatic follows the size of your screen.", StartPath, "StartMenuSize",
            [new("Automatic", 0), new("Small", 1), new("Large", 2)], 0, September, NeedsSeptember),
        Menu("pinned", "Layout", "Pinned apps", "The apps you pinned, at the top.", StartPath, "ShowPinnedSection", OnOff, 1, September, NeedsSeptember),
        Menu("recent", "Layout", "Recent section", "Called Recommended on older versions.", StartPath, "ShowRecentSection", OnOff, 1, September, NeedsSeptember),
        Menu("all-apps", "Layout", "All apps", "The full list below the rest.", StartPath, "ShowAllAppsSection", OnOff, 1, September, NeedsSeptember),
        Menu("all-view", "Layout", "Show all apps as", "How the full list is arranged.", StartPath, "AllAppsViewMode",
            [new("Categories", 0), new("Grid", 1), new("List", 2)], 0, NewStart, NeedsNewStart),
        Menu("start-layout", "Layout", "Give more room to", "Splits the menu between pins and recommendations.", Advanced, "Start_Layout",
            [new("Even split", 0), new("Pinned apps", 1), new("Recommendations", 2)], 0,
            v => v.Is11 && !NewStart(v), "Windows 11 before the newer Start menu"),
        Menu("user-info", "Layout", "My name and picture", "At the bottom of the menu.", StartPath, "HideUserInformation",
            OnOffReversed, 0, September, NeedsSeptember),

        Menu("new-apps", "What it suggests", "Recently added apps", "Apps you just installed.", StartPath, "ShowRecentList", OnOff, 1, Is11, Needs11),
        Menu("most-used", "What it suggests", "Most used apps", "Windows needs app tracking on for this.", StartPath, "ShowFrequentList", OnOff, 0, Is11, Needs11),
        Menu("suggested-files", "What it suggests", "Recent and suggested files", "Files you opened lately.", StartPath, "ShowSuggestedFiles",
            OnOff, 1, September, NeedsSeptember),
        Menu("jump-lists", "What it suggests", "Recent files in jump lists and File Explorer",
            "On older versions this also turns off recent files in Start.", Advanced, "Start_TrackDocs", OnOff, 1, Any, AnyWindows),
        Menu("tips", "What it suggests", "Tips and app adverts", "Suggestions from Microsoft.", Advanced, "Start_IrisRecommendations", OnOff, 1, Is11, Needs11),
        Menu("account-nags", "What it suggests", "Account reminders", "Prompts to back up or sign in.", Advanced, "Start_AccountNotifications",
            OnOff, 1, Is11, Needs11),
    ];

    private static bool Any(WindowsVersion v) => true;
    private static bool Is10(WindowsVersion v) => !v.Is11;
    private static bool Is11(WindowsVersion v) => v.Is11;
    private static bool September(WindowsVersion v) => v.HasSeptember2026;
    private static bool NewStart(WindowsVersion v) => v.Has24H2Update(7171);

    private static Setting Bar(string id, string group, string name, string help, string value, Choice[] choices, int standard,
        Func<WindowsVersion, bool> available, string needs) =>
        new(id, Page.Taskbar, group, name, help, new(Advanced, value), choices, standard, available, needs);

    private static Setting Colour(string id, string name, string help, string value, Choice[] choices, int standard) =>
        new(id, Page.Taskbar, "Colour", name, help, new(Colours, value), choices, standard, Any, AnyWindows);

    private static Setting Menu(string id, string group, string name, string help, string path, string value, Choice[] choices, int standard,
        Func<WindowsVersion, bool> available, string needs) =>
        new(id, Page.Start, group, name, help, new(path, value), choices, standard, available, needs);
}
