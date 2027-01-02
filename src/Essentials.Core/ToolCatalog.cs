namespace Essentials.Core;

/// <summary>What the menu says about a tool, whether or not it is built yet.</summary>
/// <param name="Icon">Stroke-only path data on a 24 by 24 grid.</param>
/// <param name="Needs">Libraries, drivers and permissions that the tool depends on.</param>
/// <param name="Limit">What the tool cannot do well on Windows.</param>
public sealed record ToolInfo(
    string Id,
    string Name,
    string Summary,
    string[] Features,
    string Needs,
    string Limit,
    string Icon,
    string Keywords)
{
    public bool Matches(string query)
    {
        var text = $"{Name} {Summary} {Keywords} {string.Join(' ', Features)}";
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Every planned tool, in menu order.</summary>
public static class ToolCatalog
{
    public static IReadOnlyList<ToolInfo> All { get; } =
    [
        new("game-overlay", "Game Overlay",
            "See your frame rate and hardware load all the time, in games and on the desktop.",
            ["FPS and frametime graph", "CPU and GPU usage and temperature", "RAM usage", "Choose what shows, where, and how big"],
            "Administrator permission for the frame rate, because Windows only shows frame times to administrators. Windows asks each time you start Essentials and use it. Nothing to install.",
            "Shows on the desktop, in programs and in borderless or windowed games. It never touches the game itself, so it can't draw over true exclusive fullscreen. It hides while a known anti-cheat runs unless you allow it, because no anti-cheat promises to accept overlays.",
            "M3 5H21V17H3Z M6 13H8.5L10.5 9L13.5 14.5L15 12H18 M9 20.5H15",
            "fps counter temps osd performance"),

        new("hardware-monitor", "Hardware Monitor",
            "Read fan speeds, voltages, temperatures and power draw.",
            ["Fan speeds, voltages and power", "CPU, GPU, drive and board temperatures", "Lowest, highest and average values", "Log a session to find what is slowing you down"],
            "Nothing for load, clocks, memory and most graphics card sensors. Case fans, voltages, and processor temperature and power need administrator permission and the separate PawnIO driver.",
            "Those extra sensors stay off until you turn them on. Some anti-cheats object to hardware drivers, and FACEIT has blocked PawnIO. An installed driver stays on the PC until you uninstall it.",
            "M12 3A9 9 0 1 1 12 21A9 9 0 1 1 12 3Z M12 10A2 2 0 1 1 12 14A2 2 0 1 1 12 10Z M12 10C11 7 13 5 15.5 5.7 M14 12C17 11 19 13 18.3 15.5 M12 14C13 17 11 19 8.5 18.3 M10 12C7 13 5 11 5.7 8.5",
            "sensors rpm watts volts temps diagnose"),

        new("benchmark", "Benchmark",
            "Record a game run and compare it with your last settings.",
            ["Average FPS, 1% and 0.1% lows", "Frametime graph for each run", "Compare runs side by side", "Label runs with the settings you used"],
            "Administrator permission to read frame times, shared with Game Overlay.",
            "Two runs only compare fairly if you play the same section. The tool can flag noisy runs but cannot fix them.",
            "M12 6A7.5 7.5 0 1 1 12 21A7.5 7.5 0 1 1 12 6Z M12 13.5V9.5 M9.5 3H14.5 M12 3V6 M18 6.5L19.5 8",
            "fps compare test performance lows"),

        // Before the tools it changes, because tools stop in this order and it has to put things back first.
        new("game-profiles", "Game Profiles",
            "Set up your PC for a game once. It happens by itself every time you play.",
            ["Shows or hides the overlay, with its own look for each game", "Sets app volumes, such as Discord louder and music quieter", "Changes how much a clip saves", "Puts your other windows where you want them", "Puts everything back when you quit"],
            "Nothing extra. It uses Game Overlay, Volume Mixer, Clips and Window Manager.",
            "It finds games from Steam, Epic, GOG, Ubisoft, Xbox and Riot, and ones that Windows recognises. Others you add by hand. It never touches the game itself, so it can't change settings inside a game.",
            "M7 7H17A5 5 0 0 1 21.5 13.5L20.5 17A2.3 2.3 0 0 1 16.5 17.5L15 15H9L7.5 17.5A2.3 2.3 0 0 1 3.5 17L2.5 13.5A5 5 0 0 1 7 7Z M8 9.5V12.5 M6.5 11H9.5 M15.5 11H17.5",
            "automatic per game settings switch steam gaming mode"),

        new("window-manager", "Window Manager",
            "Put every window exactly where you want it, at the size you want.",
            ["Set an exact width, height and position", "Save preset sizes and apply them with a shortcut", "Build your own layouts and drop windows into them with Shift", "Pin a window above the others", "Save where all your windows are, and put them back"],
            "Nothing extra. Windows covers all of this.",
            "It can't move windows that run as administrator. Some apps have a smallest size or refuse to be resized, and games in exclusive fullscreen have no window to move.",
            "M3 4H13V20H3Z M16 4H21V11H16Z M16 14H21V20H16Z",
            "resize dimensions snap zones always on top pin presets arrange"),

        new("app-launcher", "App Launcher",
            "Press a shortcut, type a few letters, open the app.",
            ["Finds apps, Steam and Epic games, and Windows settings", "Learns what you open most", "Quick sums, web addresses and your own shortcuts"],
            "Nothing extra.",
            "The shortcut only works while Essentials is running. Copilot or PowerToys may hold Alt+Space, and then it picks other keys.",
            "M3 7H21V17H3Z M6.5 10L8.5 12L6.5 14 M11 14H16",
            "run start quick open spotlight"),

        new("image-resizer", "Image Resizer",
            "Resize pictures straight from the right-click menu.",
            ["Right-click any number of pictures and pick a size", "Preset and custom sizes, or cut to an exact shape", "Keep the original, or replace it and send it to the Recycle Bin", "Convert to JPEG, PNG or WebP, and remove location details"],
            "Magick.NET (Apache-2.0) to read and write the pictures. Nothing to install.",
            "On Windows 11 the first right-click menu only accepts packaged, signed apps. Without a signing certificate it sits under Show more options. HEIC photos are saved as JPEG or PNG.",
            "M3 10H14V21H3Z M3 18L7 14L10.5 17.5L12 16L14 18 M14.5 3H21V9.5 M21 3L15.5 8.5",
            "photo picture scale shrink"),

        new("volume-mixer", "Volume Mixer",
            "Turn each app up or down and switch speakers quickly.",
            ["A slider, mute and level meter for every app", "Switch output device with a click or a shortcut", "Send one app to a different device", "Turn the app in front up, down or off with a shortcut"],
            "Nothing extra.",
            "Microsoft has no official way to switch devices from an app. The unofficial way is widely used, but an update could break it. Apps that take full control of a device ignore their slider.",
            "M6 3V21 M12 3V21 M18 3V21 M3.5 14H8.5 M9.5 8H14.5 M15.5 16H20.5",
            "sound audio speakers headphones output"),

        new("taskbar", "Taskbar & Start",
            "Change how the taskbar and Start menu look and behave.",
            ["Move, shrink, align and auto-hide the taskbar", "Choose its buttons, colour and clock", "Resize the Start menu and hide its sections", "Save setups, and undo every change"],
            "Nothing extra. Moving the taskbar and hiding Start sections need Windows 11 with the September 2026 update.",
            "It changes only what Windows allows. A fully clear taskbar on Windows 11 would mean loading code into Explorer, which updates often break.",
            "M3 4H21V20H3Z M3 15.5H21 M7.5 17.8H9 M11.25 17.8H12.75 M15 17.8H16.5",
            "start menu customise customize explorer"),

        new("file-search", "File Search",
            "Find any file or folder as fast as you can type.",
            ["Results as you type, best match first", "Filter by type, size and date", "Open, drag out, copy the path or show in folder", "Opens over anything with a shortcut", "Shows how big folders are"],
            "Nothing extra. The first scan is much faster with administrator rights, which Windows asks for once. It also works without them.",
            "It searches names, not what is inside files. USB sticks and network drives stay off until you turn them on, because they need a slower scan.",
            "M10.5 3.5A7 7 0 1 1 10.5 17.5A7 7 0 1 1 10.5 3.5Z M15.5 15.5L21 21",
            "everything find folders index"),

        new("screenshots", "Screenshots",
            "Capture any part of your screen, mark it up, or copy the words in it.",
            ["Capture an area, a window or everything", "Copy the text from anything on screen", "Arrows, text, shapes, pen and numbers", "Crop, and blur or block out private details", "Copy or save in one press", "Shortcuts that work in every app"],
            "Nothing extra.",
            "Blurred text can sometimes be worked out. Use a solid block for passwords. Games in exclusive fullscreen and protected video can come out black.",
            "M7 2V17H22 M2 7H17V22",
            "snip capture annotate crop blur ocr copy text read extract"),

        new("archives", "Archives",
            "Open and make compressed files without a separate app.",
            ["Extract ZIP, RAR, 7z, TAR, ISO and more", "Look inside and take only the files you want", "Compress to ZIP, 7z or TAR.GZ, with a password or in parts", "Add, delete and test files in an archive", "Extract or compress from the right-click menu"],
            "7-Zip's 7z.dll (LGPL, with the unRAR licence for RAR). Writing those formats from scratch would be slower and could corrupt files.",
            "It can open RAR files but never create them, because the RAR licence forbids it. On Windows 11 the right-click entries sit under Show more options.",
            "M3 8L5.5 3H18.5L21 8V21H3Z M3 8H21 M12 8V10 M12 11.5V13.5 M10.5 15.5H13.5V18H10.5Z",
            "zip rar 7z unzip compress extract"),

        new("clips", "Clips",
            "Record your screen with sound, then play and trim the result.",
            ["Record a screen, window or game with computer sound and your microphone", "Clip the last few seconds or minutes with a hotkey you choose", "Trim without losing quality, or export to a size limit or GIF", "Plays common video and sound files, with subtitles, speed and frame steps"],
            "Windows 10 version 2004 or newer. FFmpeg comes with the app. A graphics card encoder is used when there is one.",
            "It only uses ordinary Windows screen capture and never touches the game. Protected video, such as Netflix, records as black. Games in exclusive full screen may need borderless mode.",
            "M3 5H21V19H3Z M10 9L15 12L10 15Z",
            "video record recorder player trim vlc capture"),

        new("clipboard-history", "Clipboard History",
            "Search everything you copied and paste it again.",
            ["Opens over anything with a shortcut, and pastes where you were", "Keeps text, links, pictures and files", "Pin what you use often", "Leaves out copies that password managers mark as private", "Stays on this PC, encrypted"],
            "Nothing extra. It is off until you turn it on.",
            "A password that you copy by hand from a web page or a note is saved like any other text. It can't paste into apps that run as administrator.",
            "M5 5H19V21H5Z M9 3H15V7H9Z M8.5 11.5H15.5 M8.5 15.5H13",
            "paste copy copied text snippets pin win+v"),
    ];
}
