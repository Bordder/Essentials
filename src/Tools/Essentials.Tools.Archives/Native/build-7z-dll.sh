#!/bin/bash
# Builds 7z.dll from Igor Pavlov's own source, so nobody has to trust a repackaged binary.
# https://7-zip.org links to this repository as the official one. No source is changed.
#   apt-get install -y g++-mingw-w64-x86-64-posix
#   build-7z-dll.sh 26.07
set -euo pipefail
version=$1; here=$(dirname "$(realpath "$0")"); work=$(mktemp -d)
git -c advice.detachedHead=false clone -q --depth 1 --branch "$version" https://github.com/ip7z/7zip "$work/7zip"
commit=$(git -C "$work/7zip" rev-parse HEAD)
cd "$work/7zip/CPP/7zip/Bundles/Format7zF"
cross=x86_64-w64-mingw32
# The makefile only knows MinGW on Windows itself, which these two variables make it assume.
SYSTEMDRIVE=1 MSYSTEM=1 make -s -j"$(nproc)" -f makefile.gcc O=b/g IS_X64=1 MY_ARCH_2="-m64" \
    CC=$cross-gcc-posix CXX=$cross-g++-posix RC=$cross-windres \
    LDFLAGS="-shared -static -s ../../Archive/Archive2.def -Wl,--dynamicbase,--nxcompat,--high-entropy-va" \
    CFLAGS_WARN_WALL="-Wall" 2>"$work/log" || { tail -30 "$work/log"; exit 1; }
cp b/g/7z.dll "$here/7z.dll"
sed 's/\r$//' "$work/7zip/DOC/License.txt" > "$here/7-Zip license.txt"
{ echo "7-Zip $version"; echo "source  https://github.com/ip7z/7zip commit $commit"; echo "built   Native/build-7z-dll.sh with $($cross-g++-posix --version | head -1)"; echo "sha256  $(sha256sum < "$here/7z.dll" | cut -d' ' -f1)"; } > "$here/7z.dll.txt"
cat "$here/7z.dll.txt"; rm -rf "$work"
