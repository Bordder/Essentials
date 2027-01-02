#!/bin/bash
# Builds the FFmpeg libraries for Clips from the projects' own source, so nobody has to trust a repackaged binary.
# https://ffmpeg.org/download.html names github.com/FFmpeg/FFmpeg as its mirror. No source is changed.
# LGPL 2.1 or later: no GPL or nonfree parts, no network, and only the encoders, file writers and filters Clips uses.
#   apt-get install -y mingw-w64 libz-mingw-w64-dev nasm meson ninja-build cmake pkg-config   (Ubuntu 24.04)
#   build-ffmpeg.sh             writes the Windows DLLs beside this script
#   build-ffmpeg.sh linux DIR   writes the same version for Linux to DIR; the tests want tests/Essentials.Clips.Tests/Native
set -euo pipefail
target=${1:-windows}; here=$(dirname "$(realpath "$0")"); work=${WORK:-$(mktemp -d)}; pre=$work/$target; jobs=$(nproc)
[ "$target" = linux ] && set -- linux "$(realpath -m "$2")" # the build changes folder
mkdir -p "$pre/lib/pkgconfig" "$pre/include"
# These two are C++, and FFmpeg links with C.
addstd() { grep -q '^Libs:.*stdc++' "$pre/lib/pkgconfig/$1.pc" || sed -i 's/^Libs:.*/& -lstdc++/' "$pre/lib/pkgconfig/$1.pc"; }

# name, repository, tag or branch, exact commit
# FFmpeg: not a release, because 9.1 can't keep recording a screen that isn't changing. It needs gfxcapture's dup_frames.
# nv-codec-headers: 12.2 on purpose. Newer ones refuse older NVIDIA drivers.
sources=(
"ffmpeg   https://github.com/FFmpeg/FFmpeg.git                   d54a7f72202e186fa0e575fd24f6a083a4140938"
"nvidia   https://github.com/FFmpeg/nv-codec-headers.git         c69278340ab1d5559c7d7bf0edf615dc33ddbba7"
"amf      https://github.com/GPUOpen-LibrariesAndSDKs/AMF.git    57ee0cfb0e1a08d9041f77435653794c1b012be0"
"vpl      https://github.com/intel/libvpl.git                    614c133fb0996eb3058af8ad297cbe7c8db01b31"
"dav1d    https://github.com/videolan/dav1d.git                  fea5342874fecce9020b0580073962b1e4999b15"
"openh264 https://github.com/cisco/openh264.git                  1bca62311e447fd9c39fc93de2c4b96cd5ce971c"
"mingw    https://github.com/mingw-w64/mingw-w64.git             9b3dd0125792fe94d16cacdc596dbd42fca1b369"
)
for line in "${sources[@]}"; do
    read -r name url commit <<<"$line"
    [ -d "$work/$name/.git" ] && continue
    git init -q "$work/$name"; cd "$work/$name"
    case $name in amf) git sparse-checkout set amf/public/include ;; mingw) git sparse-checkout set mingw-w64-headers/include ;; esac
    git fetch -q --depth 1 --filter=blob:none "$url" "$commit"
    git config remote.origin.url "$url"; git config remote.origin.promisor true; git config remote.origin.partialclonefilter blob:none
    git -c advice.detachedHead=false checkout -q FETCH_HEAD
    [ "$(git rev-parse HEAD)" = "$commit" ]
done

if [ "$target" = windows ]; then
    cross=x86_64-w64-mingw32
    cat > "$work/cross.ini" <<INI
[binaries]
c = '$cross-gcc-posix'
cpp = '$cross-g++-posix'
ar = '$cross-ar'
strip = '$cross-strip'
windres = '$cross-windres'
[host_machine]
system = 'windows'
cpu_family = 'x86_64'
cpu = 'x86_64'
endian = 'little'
INI
    crossfile=(--cross-file "$work/cross.ini")
    # Ubuntu's Windows headers predate parts of the screen capture API. Take only those headers from the newer release.
    cp "$work"/mingw/mingw-w64-headers/include/{windows.graphics,windows.ui.composition,windows.system,windows.foundation}*.h "$pre/include/"
    cp "$work"/mingw/mingw-w64-headers/include/{windows.ui,windowscontracts,dispatcherqueue}.h "$pre/include/"
else crossfile=(); fi

make -s -C "$work/nvidia" install PREFIX="$pre" >/dev/null
mkdir -p "$pre/include/AMF"; cp -r "$work/amf/amf/public/include/." "$pre/include/AMF/"

meson setup "$work/dav1d-$target" "$work/dav1d" "${crossfile[@]}" --prefix="$pre" --libdir=lib --default-library=static --buildtype=release \
    -Denable_tools=false -Denable_tests=false >/dev/null
ninja -C "$work/dav1d-$target" install >/dev/null
meson setup "$work/openh264-$target" "$work/openh264" "${crossfile[@]}" --prefix="$pre" --libdir=lib --default-library=static --buildtype=release \
    -Dtests=disabled >/dev/null
ninja -C "$work/openh264-$target" install >/dev/null
addstd openh264
export PKG_CONFIG_LIBDIR=$pre/lib/pkgconfig PKG_CONFIG_PATH=

common=(--prefix="$pre/out" --enable-shared --disable-static --disable-programs --disable-doc --disable-debug --disable-network
    --disable-avdevice --disable-autodetect --enable-zlib --enable-libdav1d --enable-libopenh264 --pkg-config=pkg-config --pkg-config-flags=--static
    --disable-muxers --enable-muxer=mp4,mov,ipod,matroska,webm,gif
    --disable-filters --enable-filter=scale,fps,format,setsar,transpose,hflip,vflip,split,palettegen,paletteuse,atempo,aresample,aformat,null,anull,realtime,testsrc2
    --disable-encoders)
encoders=aac,gif,libopenh264
if [ "$target" = windows ]; then
    cmake -S "$work/vpl" -B "$work/vpl-build" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX="$pre" -DCMAKE_INSTALL_LIBDIR=lib \
        -DCMAKE_SYSTEM_NAME=Windows -DCMAKE_SYSTEM_PROCESSOR=x86_64 -DCMAKE_C_COMPILER=$cross-gcc-posix -DCMAKE_CXX_COMPILER=$cross-g++-posix -DCMAKE_RC_COMPILER=$cross-windres \
        -DBUILD_SHARED_LIBS=OFF -DBUILD_TESTS=OFF -DBUILD_EXAMPLES=OFF -DINSTALL_EXAMPLES=OFF >/dev/null
    ninja -C "$work/vpl-build" install >/dev/null
    addstd vpl
    common+=(--arch=x86_64 --target-os=mingw32 --enable-cross-compile --cross-prefix=$cross- --cc=$cross-gcc-posix --cxx=$cross-g++-posix
        --enable-w32threads --enable-d3d11va --enable-dxva2 --enable-mediafoundation --enable-ffnvcodec --enable-nvenc --enable-amf --enable-libvpl
        --enable-filter=gfxcapture,hwdownload
        --extra-cflags="-I$pre/include" --extra-cxxflags="-I$pre/include" --extra-ldflags="-static -L$pre/lib")
    encoders+=,h264_nvenc,hevc_nvenc,av1_nvenc,h264_amf,hevc_amf,av1_amf,h264_qsv,hevc_qsv,av1_qsv,h264_mf,hevc_mf,av1_mf
else common+=(--enable-pthreads --extra-cflags="-I$pre/include" --extra-ldflags="-L$pre/lib"); fi

mkdir -p "$work/build-$target"; cd "$work/build-$target"
"$work/ffmpeg/configure" "${common[@]}" --enable-encoder=$encoders > configure.log 2>&1 || { tail -20 configure.log; tail -20 ffbuild/config.log; exit 1; }
for part in $( [ "$target" = windows ] && echo gfxcapture_filter ) $(tr ',' '\n' <<<"$encoders" | sed 's/$/_encoder/'); do
    grep -qi "^CONFIG_${part}=yes" ffbuild/config.mak || { echo "$part is missing from this build"; exit 1; }
done
grep -q '^CONFIG_GPL=yes\|^CONFIG_NONFREE=yes' ffbuild/config.mak && { echo "Not an LGPL build"; exit 1; }
make -s -j"$jobs" > make.log 2>&1 || { grep -iE 'error|undefined' make.log | head -20; exit 1; }
make -s install >/dev/null 2>&1

if [ "$target" = linux ]; then mkdir -p "$2"; for f in "$pre"/out/lib/lib*.so.[0-9]*; do [[ $f =~ \.so\.[0-9]+$ ]] && cp -L "$f" "$2/"; done; ls "$2"; exit; fi
rm -f "$here"/*.dll; cp "$pre"/out/bin/*.dll "$here/"; $cross-strip "$here"/*.dll; chmod 644 "$here"/*.dll
{
    echo "FFmpeg, under the GNU Lesser General Public License 2.1 or later. Source: https://github.com/FFmpeg/FFmpeg commit $(git -C "$work/ffmpeg" rev-parse HEAD)"
    echo "Build script: Native/build-ffmpeg.sh in the Essentials source. The DLLs can be replaced with your own build."; echo; cat "$work/ffmpeg/COPYING.LGPLv2.1"
    for part in "dav1d:dav1d/COPYING" "OpenH264:openh264/LICENSE" "Intel VPL:vpl/LICENSE"; do
        printf '\n\n======== %s ========\n\n' "${part%%:*}"; cat "$work/${part#*:}"
    done
    printf '\n\n======== zlib ========\n\n'; sed -n '/^Copyright/,$p' /usr/share/doc/libz-mingw-w64-dev/copyright 2>/dev/null || true
    printf '\n\n======== MinGW-w64 runtime ========\n\n'; cat /usr/share/doc/mingw-w64-x86-64-dev/copyright 2>/dev/null || true
    printf '\n\n======== AMD AMF headers ========\n\n'; sed -n '1,/\*\//p' "$pre/include/AMF/core/Version.h"
    printf '\n\n======== NVIDIA codec headers ========\n\n'; sed -n '1,/\*\//p' "$pre/include/ffnvcodec/nvEncodeAPI.h"
} > "$here/FFmpeg license.txt"
{
    for line in "${sources[@]}"; do read -r name url commit <<<"$line"; echo "$name  $url commit $commit"; done
    echo "zlib  Ubuntu package libz-mingw-w64-dev $(dpkg-query -W -f '${Version}' libz-mingw-w64-dev)"
    echo "built with Native/build-ffmpeg.sh, $($cross-g++-posix --version | head -1)"
    cd "$here"; sha256sum ./*.dll
} > "$here/FFmpeg.txt"
cat "$here/FFmpeg.txt"
