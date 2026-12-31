# Taskbar & Start

Changes the taskbar and Start menu with values that Windows reads by itself. Nothing is loaded into Explorer.

- `Engine/` has no Windows or WPF code: the list of settings, undo, originals, saved setups and the page's behaviour.
- `WindowsSettings.cs` reads and writes the current user's registry, and sets auto-hide with `SHAppBarMessage`.
- `TaskbarFader.cs` lowers the taskbar's opacity from outside. Experimental.
- `ShellRestarter.cs` restarts Explorer with Restart Manager, never by force.

`dotnet test tests` runs the tests on Windows or Linux.

Left out on purpose: the Widgets button (`TaskbarDa` is guarded by Windows' UCPD driver, and getting past it means
working around a protection) and policies (they need administrator rights).

## To check on a real PC

Wine proved the page, the registry writes, undo and restore. It has no Windows taskbar, so these are unproven:

1. Each choice changes the real taskbar or Start menu, and which ones need Restart taskbar first.
2. Position and Size work, on a PC with build 26100.9445 or 26200.9445 or later.
3. Auto-hide turns on and off at once.
4. Fade the whole taskbar does anything on Windows 11. Remove it if it does not, or if it flickers.
5. The fade returns after Restart taskbar and goes away when Essentials exits.
6. Restart taskbar brings back the taskbar, with File Explorer windows open and closed.
7. Put everything back leaves the PC as it was.
