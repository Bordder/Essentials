#!/bin/bash
# Runs a published build under Wine in a Linux container, to look at a page or try a click.
# It is a preview only. Wine cannot prove that anything works with real Explorer, games, sensors,
# audio devices or screen capture.
#
#   apt-get install -y wine wine64 xvfb xdotool imagemagick python3-fonttools fonts-liberation
#   dotnet publish src/Essentials.App -c Release -r win-x64 --self-contained -o /tmp/pub
#   scripts/wine-preview.sh setup
#   scripts/wine-preview.sh run /tmp/pub/Essentials.exe &      extra arguments go to the app
#   scripts/wine-preview.sh shot /tmp/page.png
#   scripts/wine-preview.sh wine taskkill /im Essentials.exe
#
# Click and type with: DISPLAY=:77 xdotool mousemove 300 500 click 1
set -euo pipefail
PREFIX=${ESSENTIALS_WINE_PREFIX:-/tmp/essentials-wine}
SCREEN=:77

# The clean environment matters: Ubuntu's Wine 9 can crash with "free(): invalid pointer" without it.
wine_() {
    env -i HOME="$HOME" USER="${USER:-root}" PATH=/usr/bin:/bin LANG=C.UTF-8 DISPLAY=$SCREEN WINEDEBUG=-all \
        WINEPREFIX="$PREFIX" WINEDLLOVERRIDES="mshtml=;winemenubuilder.exe=" /usr/lib/wine/wine64 "$@"
}

screen() {
    pgrep -f "Xvfb $SCREEN" >/dev/null || { rm -f /tmp/.X77-lock; Xvfb $SCREEN -screen 0 1400x900x24 >/dev/null 2>&1 & sleep 1; }
}

case "${1:-}" in
setup)
    screen
    # Without a .NET override here, Wine stops to ask about installing Mono.
    env -i HOME="$HOME" USER="${USER:-root}" PATH=/usr/bin:/bin LANG=C.UTF-8 DISPLAY=$SCREEN WINEDEBUG=-all \
        WINEPREFIX="$PREFIX" WINEDLLOVERRIDES="mscoree=;mshtml=;winemenubuilder.exe=" /usr/lib/wine/wine64 wineboot -i
    # WPF needs its fonts by name. These are stand-ins, so text widths differ a little from Windows.
    python3 -I - "$PREFIX/drive_c/windows/Fonts" <<'PY'
import glob, sys
from fontTools.ttLib import TTFont
def make(source, family, bold, name):
    font = TTFont(source)
    font['name'].names = []
    style = 'Bold' if bold else 'Regular'
    for id_, text in ((1, family), (2, style), (3, name), (4, f'{family} {style}'), (6, name)):
        font['name'].setName(text, id_, 3, 1, 0x409)
    font['OS/2'].usWeightClass = 700 if bold else 400
    font['OS/2'].fsSelection = 0x20 if bold else 0x40
    font['head'].macStyle = 1 if bold else 0
    font.save(f'{sys.argv[1]}/{name}.ttf')
regular = glob.glob('/usr/share/fonts/truetype/liberation*/LiberationSans-Regular.ttf')[0]
for family, name in (('Arial', 'arial'), ('Segoe UI', 'segoeui'), ('Bahnschrift', 'bahn')):
    make(regular, family, False, name)
    make(regular.replace('Regular', 'Bold'), family, True, name + 'b')
PY
    fonts='HKLM\Software\Microsoft\Windows NT\CurrentVersion\Fonts'
    for f in "Arial:arial" "Segoe UI:segoeui" "Bahnschrift:bahn"; do
        wine_ reg add "$fonts" /v "${f%%:*} (TrueType)" /d "${f##*:}.ttf" /f
        wine_ reg add "$fonts" /v "${f%%:*} Bold (TrueType)" /d "${f##*:}b.ttf" /f
    done
    wine_ reg add 'HKCU\Software\Microsoft\Avalon.Graphics' /v DisableHWAcceleration /t REG_DWORD /d 1 /f
    ;;
run) screen; shift; cd "$(dirname "$1")"; app=$(basename "$1"); shift; wine_ "$app" "$@" ;;
shot) DISPLAY=$SCREEN import -window root "$2" ;;
wine) screen; shift; wine_ "$@" ;;
*) sed -n '2,16p' "$0" | sed 's/^# \{0,1\}//'; exit 1 ;;
esac
