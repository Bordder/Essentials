#!/bin/bash
# Builds and runs the engine tests on real Windows code under Wine: run.sh <fixtures folder> [--large]
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
dotnet build -v q -clp:ErrorsOnly
work=$(mktemp -d)
timeout 300 ../../../../scripts/wine-preview.sh run "$PWD/bin/Debug/net10.0/win-x64/Archives.Tests.exe" "Z:$(realpath "$1")" "Z:$work" "${@:2}"
# The archives this tool made must also open in other programs.
for f in "$work"/made/{zip,zip-best,one-part}.zip; do unzip -tq "$f"; python3 -I -m zipfile -t "$f" >/dev/null; done
tar tzf "$work/made/targz.tar.gz" >/dev/null; tar tf "$work/made/tar.tar" >/dev/null
7z t "$work/made/7z.7z" >/dev/null; 7z t "$work/made/7z-parts.7z.001" >/dev/null; 7z t "-pp4ss word!" "$work/made/zip-pass.zip" >/dev/null
echo "other programs can read them"
rm -rf "$work"
