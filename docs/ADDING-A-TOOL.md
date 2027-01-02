# Adding a tool

One tool is one project in `src/Tools`. The app finds it by itself: you never edit the app, the solution
or another tool. That lets several people work on different tools at once without clashing.

## 1. Create the project

`src/Tools/Essentials.Tools.Clips/Essentials.Tools.Clips.csproj` (the name must start with `Essentials.Tools.`):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$(WindowsTarget)</TargetFramework>
    <SupportedOSPlatformVersion>10.0.19041.0</SupportedOSPlatformVersion>
    <UseWPF>true</UseWPF>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\Essentials.Core\Essentials.Core.csproj" />
  </ItemGroup>
</Project>
```

`WindowsTarget` is set once in `Directory.Build.props`. It includes the modern Windows APIs, such as screen capture,
and the app runs on Windows 10 version 2004 and later. NuGet packages and native DLLs you reference are copied beside
the app for you.

## 2. Implement `ITool`

```csharp
using Essentials.Core;

namespace Essentials.Tools.Clips;

public sealed class ClipsTool : ITool
{
    private IToolContext _context = null!;

    public string Id => "clips"; // must match the entry in ToolCatalog

    public void Start(IToolContext context)
    {
        _context = context;
        if (Hotkey.TryParse("Ctrl+Alt+R", out var key) && context.Hotkeys.TryRegister(key, Record) is null)
            context.Log("Ctrl+Alt+R is taken");
    }

    public object CreateView() => new ClipsView();

    public void Stop() { }

    private void Record() { }
}
```

`ClipsView` is a normal WPF `UserControl`. The ids are in `src/Essentials.Core/ToolCatalog.cs`: `game-overlay`,
`hardware-monitor`, `benchmark`, `window-manager`, `app-launcher`, `image-resizer`, `volume-mixer`, `taskbar`,
`file-search`, `screenshots`, `archives`, `clips`, `clipboard-history`.

The menu switches the tool from "Not built yet" to "Ready" as soon as its project exists. Update its text in
`ToolCatalog` if what you built differs from the plan there.

## Working beside other tools

Work in your own copy of the source, not in the shared folder. When your tool is finished, copy back only your
`src/Tools/...` folder (plus `src/Shared/...` if you made one, without `bin` and `obj`), and edit only your own entry
in the shared `ToolCatalog.cs`. Never copy the whole tree back: that would undo somebody else's work.

`dotnet build` works on Linux too. To look at your page there, use `scripts/wine-preview.sh`: its header lists the
packages and steps. Wine is a preview, not proof. Anything that touches Explorer, games, sensors, audio devices, the
taskbar or screen capture has to be tried on a real Windows PC before you call it done.

## What the app gives you

| You need | Use |
| --- | --- |
| A folder for your files | `context.DataFolder` |
| Saved settings | `context.Settings.Load<MySettings>()` and `Save(settings)` |
| To be in the settings backup | Nothing, if you use `context.Settings`. Otherwise see below |
| A system-wide shortcut | `context.Hotkeys.TryRegister(...)`, which returns null when it is taken |
| A right-click entry in Explorer | `context.ExplorerMenu`, see below |
| To bring the app forward with your page open | `context.OpenPage()` |
| A log | `context.Log(message, error)` |
| An update not to interrupt your work | `using (Work.Begin("Clips is recording"))` around it |
| Tray icon, start with Windows, theme | The app has these. Do not add your own. |

All `ITool` calls arrive on the UI thread. Do slow work with `Task.Run`. If `Start` or `CreateView` throws, the
app shows the message on the tool's page and keeps going.

The view stays alive while the person looks at other tools. It is dropped when they press Close tool, so stop
timers in its `Unloaded` event and restart them in `Loaded`.

## Settings backup

The backup on the Settings page copies every tool's settings.json as it is, so new settings are in it by themselves.
Other files are not: recordings, history and caches belong there. Implement `IBackUp` beside `ITool` only when

- something in settings.json means nothing on another PC, such as a device id or what to put back after a game. Name it in `ThisPcOnly`.
- the person set up something outside settings.json, such as a Windows setting or right-click entries. Return it from
  `BackUp` and put it back in `Restore`. Undoing a restore uses the same two, so `Restore` must also be able to switch things off.

Paths in the person's own folders are adjusted to the new PC for you. A restore happens while the app starts, before `Start`.

## Right-click entries and commands from outside

Implement `IToolCommands` beside `ITool`. The app calls it for right-click entries and for command lines:

```csharp
public sealed class ArchivesTool : ITool, IToolCommands
{
    // On the UI thread, once per click, with every selected path.
    public void Run(string action, IReadOnlyList<string> files)
    {
        if (action == "extract-here") _ = Task.Run(() => ExtractAsync(files));
        else _context.OpenPage();
    }
}
```

Add the entries when the person switches them on in your page, never by default, and offer a way to remove them:

```csharp
context.ExplorerMenu.Set("Archives",
    new ExplorerMenuItem("extract-here", "Extract here", ".zip", ".7z", ".rar"),
    new ExplorerMenuItem("compress", "Compress to ZIP", ExplorerMenuLayout.AnyFile, ExplorerMenuLayout.Folder));
context.ExplorerMenu.Remove();   // and context.ExplorerMenu.IsOn for the switch
```

- `Set` replaces all of your entries. If several apply to the same file type they go in a submenu with your title.
  An `AnyFile` entry and a ".zip" entry are separate targets, so a ZIP file shows both.
- `AppliesTo` takes file endings, `AnyFile` or `Folder`. Actions may contain letters, digits and dashes.
- Explorer hands over the whole selection in one call, with no limit on the number of files, and starts Essentials by
  the clock if it is closed. It stays running there afterwards.
- The app window may be hidden, so show your own progress window or call `OpenPage()`.
- Catch your own errors. If `Run` throws, the app closes your open page and shows the message instead.
- On Windows 11 the entries are under Show more options. The first menu needs a signed package.

The same thing from a command line, for shortcuts and scripts:

```
Essentials.exe --tool archives --action extract-here -- "C:\a.zip" "C:\b.zip"
```

Separate launches that arrive within about a third of a second become one `Run` call.

**Still to try on a real PC:** clicking an entry in real Explorer, with Essentials open and closed, with more than 100
files, and from a submenu. The cloud tests cover the registry entries, the COM object and the command line, but Wine
cannot carry this COM call between two programs.

## Look

Use `DynamicResource` with these keys so the tool follows light and dark:
`BackBrush`, `PanelBrush` (the page you sit on), `RaisedBrush`, `LineBrush`, `TextBrush`, `MutedBrush`,
`ProblemBrush`, `AccentBrush` with `OnAccentBrush` on top.

Styles: `TitleText`, `HeadingText`, `BodyText`, `MutedText`, `PlainButton`, `PrimaryButton`. Normal WPF controls
such as `Slider`, `ComboBox`, `CheckBox` and `DataGrid` are themed already. Yellow is only a fill with dark text
on it, because yellow text is unreadable on the light theme. The page already shows the tool's name.

## Shared code

Put code that two tools need in `src/Shared/<Name>` and reference it from both. Expected: frame times
(Game Overlay and Benchmark) and sensors (Game Overlay and Hardware Monitor).

Create Windows' COM objects with `ComObjects.Create<T>(classId)`, never `new SomeComClass()`. Two tools that each declare
the same COM class break each other: whichever comes second gets an `InvalidCastException`.

## Rules that keep people from getting banned

These come from the owner and are not optional.

- Never inject code into a game, hook its graphics calls, or read or write its memory. No `OpenProcess` on a game
  with memory rights, no `SetWindowsHookEx` into other processes, no DLL injection.
- Read frame times from Windows event tracing (PresentMon does this). Draw the overlay as an ordinary transparent,
  click-through, topmost window. It then cannot show over exclusive fullscreen. Say so in the tool. Do not work around it.
- Kernel drivers are off until the person turns them on, and everything else must work without them.
- Never hide from, disable or work around an anti-cheat. If one objects, the tool switches the feature off.

No tool can promise that every anti-cheat accepts it, so do not claim that in the app.

## Administrator rights

The app runs as a normal user, and must stay that way: as administrator, everything App Launcher opens would be
administrator too, and drag and drop from Explorer would stop working. A tool that needs more rights ships a small
helper exe with its own `requireAdministrator` manifest and talks to it over a named pipe limited to the current
user. Start it only when the person turns that feature on.
