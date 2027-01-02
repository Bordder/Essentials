# Frame times and sensors

Used by Game Overlay, Hardware Monitor and Benchmark.

- `Essentials.Telemetry`: all the rules and maths, with no Windows calls. Tests are in `tests/Essentials.Telemetry.Tests`.
- `Essentials.Telemetry.Windows`: `TelemetryService.Shared`, the one source of live readings, plus the chart and shortcut box.
- `src/Tools/Essentials.Helper`: the only part that runs as administrator. It is not a tool. It sits in `src/Tools`
  because the app builds every project there, which is what puts the exe beside the app in a self-contained build.

## How it works

Load, clocks, memory, processor power (Windows' Energy Meter counter) and most graphics card sensors come from Windows counters and the card maker's library, as a normal user.
Frame times need the helper. It listens to Windows' own present events (DXGI, Direct3D 9, and the graphics kernel for
Vulkan and OpenGL). Processor temperature, fans and voltages need the helper and the PawnIO driver.

The helper is started on a click or shortcut, stays until the app exits so Windows asks once, and accepts two on/off switches over a
pipe limited to the current user. Both sides check the other's process id.

Benchmark also records every game from start to quit (`GameSessions.cs` and `SessionTracker`). `Essentials.Games` says when a
game starts and quits. That recording never starts the helper by itself: Windows' question would throw the person out of a
fullscreen game. It uses frame times only when the person has already said yes, and drops them beside a known anti-cheat.

## Not negotiable

- Never open a game process. Use process names and window calls only. `Process.MainModule` and similar open the process.
- The driver switch never turns itself on, is not remembered, and turns off when `AntiCheat` recognises one.
- The overlay shows everywhere by default (the owner asked for that), but its window is closed, not hidden, while a known anti-cheat runs, unless the person allowed it.
- Do not hide the overlay from screen capture. That is what cheats do.

## Not proven yet

Only a real Windows PC can show whether dwm.exe reports the desktop's frame rate, whether the frame rate matches a game's own counter (DirectX 9, 11, 12, Vulkan, OpenGL),
whether the sensors read correctly on given hardware, and how anti-cheats react.
Frames made by driver-level frame generation (AMD AFMF, NVIDIA Smooth Motion) may not be counted.
Intel Arc cards only report temperature and power with the extra sensors on, and not next to an AMD processor.
