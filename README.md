# Essentials

One Windows app that holds twelve everyday tools: volume mixer, app launcher, file search, archives, image resizer,
screenshots, window manager, taskbar settings, clips, game overlay, hardware monitor and benchmark.

**This is a beta** and has had very little testing on real Windows. Known problems in beta 2, being fixed: Clips can crash
while loading clip pictures, and Clips and Volume Mixer can break each other's sound. Downloads are under [Releases](https://github.com/alfbaggers/Essentials/releases). The app is not signed, so
Windows SmartScreen will probably warn about it.

Nothing injects into, hooks or reads the memory of a game. Nobody can promise how every anti-cheat reacts, so try the
game tools offline first.

What still has to be tried on a real Windows PC is in [docs/PC-TESTS.md](docs/PC-TESTS.md).

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build.

```
dotnet run --project src/Essentials.App
dotnet test tests/Essentials.Core.Tests
dotnet publish src/Essentials.App -c Release -r win-x64 --self-contained -o publish
```

- `src/Essentials.Core` has no UI: the tool contract, the catalogue, menu behaviour, settings and shortcuts.
- `src/Essentials.App` is the WPF app.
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
