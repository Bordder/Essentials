# What to try on your PC

Everything here passed its automated tests and opened in a Windows stand-in. Little of it has been tried on real Windows.
Write down what goes wrong, with a screenshot if you can. The log is at `%LocalAppData%\Essentials\essentials.log`.

**Do the game tests offline, in a game without anti-cheat.** Nothing touches the game, but nobody can promise how
every anti-cheat reacts.

**Want a desktop icon?** Use Settings > Add desktop shortcut. Don't drag Essentials.exe out of its folder.

**Clips says Windows blocked a file?** That is Smart App Control, because the app isn't signed yet. The other tools still work.

## Before anything else: the setup file

- Run `Essentials-<version>-setup.exe`. Does Windows let it start? If Smart App Control blocks it, use the zip instead.
- Is Essentials in the Start menu afterwards, and does it still have your settings from the unzipped copy?
- When you're done testing everything: uninstall it under Settings > Apps > Installed apps while it's open. The right-click
  entries, Start with Windows and the taskbar changes should be gone too.

## First: 15 minutes

1. **Menu:** scroll, search, open and close a few tools, and switch between light and dark.
2. **Volume Mixer:** turn on clipping in Clips first, then play music. Move its slider, mute it, then switch between speakers and headphones.
3. **App Launcher:** press Alt+Space. Are your apps listed with their icons? Open one.
4. **File Search:** choose Scan fast, say yes to Windows, then search for a file you know.
5. **Screenshots:** press Shift+PrintScreen, pick an area, blur something, copy it and paste it into another app.
   Then press Ctrl+Alt+T, drag over some words in a picture or a video, and paste them into Notepad.
6. **Window Manager:** set Notepad to exactly 1280 by 720, pin it on top, then drag a window with Shift held down.
7. **Game Overlay:** turn it on. Does it stay on over the desktop and your browser? Then start a borderless game and
   compare the FPS with the game's own counter.
8. **Clips:** record the screen for 20 seconds with music playing, then play it back and trim it.
9. **Clip hotkey:** in Clips, turn on "Clip the last few seconds with a hotkey". Press Ctrl+Alt+S inside a game. Then
   change the length and the hotkey, and try it again.
10. **Clipboard History:** turn it on, copy a few things, then press Ctrl+Alt+V in another app and pick one. Does it paste
    where your cursor was?

## Then: the details

- **Clips:** record a single window and a borderless single-player game. Try computer sound, one app's sound and the
  microphone. Does the page say it uses the graphics card, and how much FPS do recording and clipping cost? A game in
  exclusive full screen or an HDR screen may look wrong or black.
- **Clips:** leave clipping on while the screen sleeps or while you lock the PC, then come back. Within a minute of waking up
  the page should say that clipping is on. In Task Manager, Essentials should write next to nothing to the disk.
- **Game Overlay:** tick everything. Each item should show a number. A dash means no reading, and the page says why. Processor
  temperature needs the PawnIO driver.
- **Game Overlay:** it closes itself while it sees a known anti-cheat running. That is on purpose.
- **Image Resizer and Archives:** switch on the right-click entry in each one. On Windows 11 it is under Show more
  options. Try it on one file, on several, and with Essentials closed. Check that a replaced picture is in the Recycle Bin.
- **Archives:** extract a RAR and a 7z, compress a folder, and drag files onto the page.
- **Hardware Monitor:** look at the graphics card readings. Fans, voltages and processor temperature need the PawnIO
  driver, which you install yourself. Only turn them on when you are not playing online.
- **Benchmark:** record the same part of a game twice. The two results should be close.
- **Stats after each game:** in Benchmark, open After each game and press Allow FPS. Play an offline game for over two minutes,
  switch to the desktop and back once, then quit. A card should appear in the corner within a few seconds. Does its average
  FPS fit what the game's own counter showed, and is the time on the desktop left out? Then play without pressing Allow
  FPS: Windows must not ask for permission during the game.
- **Taskbar & Start:** change one thing at a time, then use Put everything back. "Extra clear taskbar" is an experiment
  and may do nothing on Windows 11.
- **Volume Mixer:** send one app to another device, and unplug a device while sound is playing.
- **Clipboard History:** paste into Discord, Word and your browser, with a picture and with formatted text. Then copy a
  password from your password manager: it must not show up, or must disappear when the manager wipes the clipboard.
- **Two screens:** try Screenshots, Window Manager and App Launcher on both.
- **Update button:** when a newer version is out, a yellow button appears under the menu. Press it. Essentials should close,
  open again as the new version and keep your settings. Try it once while Clips is recording: it should refuse.
- **Restart the PC:** does File Search still find new files? Does Start with Windows work?

## Before you delete an unzipped copy

Uninstalling does this for you. With the zip, do it by hand: switch off the right-click entries and Start with Windows, and use Put everything back in Taskbar & Start.
