#!/bin/bash
# Builds what goes in a release: the setup file and the zip, from the version in Directory.Build.props.
# Runs on Linux. Needs the .NET 10 SDK, nsis and zip.
#
#   scripts/package.sh /tmp/release
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
out=${1:?Say which folder the files should go in}
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")
# Windows wants four numbers: 1.0.0-beta4 becomes 1.0.0.4, and a final 1.0.0 becomes 1.0.0.1000, which is higher.
case $version in *-*) numbers=${version%%-*}.${version##*[!0-9]} ;; *) numbers=$version.1000 ;; esac

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
app=$work/Essentials
mkdir -p "$out"

dotnet publish "$root/src/Essentials.App" -c Release -r win-x64 --self-contained -o "$app" -p:DebugType=none --nologo -v quiet
cp "$root/docs/PC-TESTS.md" "$app/What to try on your PC.md"
cp "$root"/licenses/*.txt "$root/THIRD-PARTY-NOTICES.md" "$app/licenses/"
for needed in Essentials.exe Essentials.Helper.exe Essentials.FileIndex.Helper.exe licenses; do
    [ -e "$app/$needed" ] || { echo "Missing from the build: $needed" >&2; exit 1; }
done

setup=$out/Essentials-$version-setup.exe
zip=$out/Essentials-$version-win-x64.zip
rm -f "$setup" "$zip"
kilobytes=$(du -sk --apparent-size "$app" | cut -f1)
(cd "$work" && zip -qr "$zip.part" Essentials && mv "$zip.part" "$zip") &
makensis -V2 -WX -DVERSION="$version" -DNUMBERS="$numbers" -DAPP="$app" -DOUT="$setup" \
    -DKILOBYTES="$kilobytes" -DMEGABYTES=$((kilobytes / 1024 + 50)) "$root/installer/essentials.nsi"
wait $!
(cd "$out" && sha256sum "$(basename "$setup")" "$(basename "$zip")")
