# Essentials

One Windows app that holds fourteen everyday tools: volume mixer, app launcher, file search, archives, image resizer,
screenshots, window manager, taskbar settings, clips, game overlay, game profiles, hardware monitor, benchmark and
clipboard history.

**This is a beta.** It passed its automated tests, but most of it has barely been used on real Windows yet. Downloads are
under [Releases](https://github.com/alfbaggers/Essentials/releases). Run `Essentials-<version>-setup.exe`. It adds
Essentials to the Start menu, needs no administrator, and can be removed again under Settings > Apps > Installed apps.
The app tells you when there is a new version and installs it when you press the button.

If you'd rather not install it, extract the whole zip and start `Essentials.exe` inside the folder.

The app is not signed, so SmartScreen will probably warn about it. Where Windows 11's Smart App Control is on, it can block
the setup file, the app or parts of it. If it blocks the setup file, try the zip. It is known to have blocked one of the
video files in beta 2, which stops Clips from working.

Nothing injects into, hooks or reads the memory of a game. Nobody can promise how every anti-cheat reacts, so try the
game tools offline first.

What still has to be tried on a real Windows PC is in [docs/PC-TESTS.md](docs/PC-TESTS.md).

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build.

```
dotnet run --project src/Essentials.App
dotnet test tests/Essentials.Core.Tests
scripts/package.sh /tmp/release
```

`package.sh` makes the setup file and the zip on Linux, and also needs `nsis` and `zip`. The app finds a new version by the
name of the attached setup file, so attach it to the release without renaming it.

To publish a version, raise it in `Directory.Build.props`, write `docs/release-notes/<version>.md` and push both. Then open
[Publish release](https://github.com/alfbaggers/Essentials/actions/workflows/release.yml) and press **Run workflow**. GitHub
builds the app and publishes the release with every file attached. Pushing code never publishes anything.

- `src/Essentials.Core` has no UI: the tool contract, the catalogue, menu behaviour, settings and shortcuts.
- `src/Essentials.App` is the WPF app.
- `installer` is the setup file. The app does the closing and cleaning up itself, in `src/Essentials.App/Maintenance.cs`.
- `src/Shared` holds code that several tools use.
- `src/Tools` holds one project per tool. See [docs/ADDING-A-TOOL.md](docs/ADDING-A-TOOL.md).

Settings and the log are in `%LocalAppData%\Essentials`.

## Why WPF on .NET 10

The tools need transparent click-through windows, global shortcuts, Win32 and COM audio calls, and sensor libraries
that are written for .NET. WPF does all of that directly and draws the whole app in one process. WinUI 3 is newer but
is poor at overlay windows. Electron would need a native helper for almost every tool and uses far more memory, which is
the wrong trade for something running beside a game. .NET 10 is supported until November 2028.

## Other people's work

FFmpeg, 7-Zip and the other libraries are listed with their licences in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
