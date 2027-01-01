#!/bin/bash
# The steps behind the "Publish release" button (.github/workflows/release.yml).
#
#   scripts/release.sh check           stops if this version is already out or has no notes
#   scripts/release.sh build FOLDER    makes every file the release needs, and notes.md. Publishes nothing.
#   scripts/release.sh publish FOLDER  puts those files on GitHub
#
# check and publish need gh, GH_TOKEN and GITHUB_REPOSITORY; publish also needs GITHUB_SHA.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")
notes=$root/docs/release-notes/$version.md
tag=v$version
stop() { echo "::error::$1"; exit 1; }

check() {
    [ -s "$notes" ] || stop "There are no release notes for $version. Add docs/release-notes/$version.md."
    # Listed rather than looked up by tag, so that an unfinished draft is found too and a network error isn't read as "not there".
    local taken
    taken=$(gh api --paginate "repos/$GITHUB_REPOSITORY/releases" --jq '.[].tag_name')
    if grep -qxF "$tag" <<<"$taken"; then
        stop "$version is already on the Releases page, so there is nothing new to publish."
    fi
}

# The source of the two LGPL parts has to sit beside the download. The commits come from the notes next to the DLLs.
source_of() { # repository, file that names the commit, folder name inside the archive
    local commit
    commit=$(grep -F "github.com/$1" "$root/src/Tools/$2" | grep -oE '\b[0-9a-f]{40}\b')
    local name=${3/COMMIT/${commit:0:12}} work
    work=$(mktemp -d)
    curl -fsSL --retry 3 -o "$work/source.tar.gz" "https://github.com/$1/archive/$commit.tar.gz"
    mkdir "$work/$name"
    tar -xzf "$work/source.tar.gz" -C "$work/$name" --strip-components=1
    tar -czf "$out/$name-source.tar.gz" -C "$work" "$name"
    rm -rf "$work"
}

build() {
    mkdir -p "$out"
    "$root/scripts/package.sh" "$out"
    source_of FFmpeg/FFmpeg "Essentials.Tools.Clips/Native/FFmpeg.txt" ffmpeg-COMMIT
    source_of ip7z/7zip "Essentials.Tools.Archives/Native/7z.dll.txt" \
        "7zip-$(sed -n '1s/^7-Zip //p' "$root/src/Tools/Essentials.Tools.Archives/Native/7z.dll.txt" | tr -d '\r')"
    {
        cat "$notes"
        printf '\nSHA-256:\n'
        (cd "$out" && sha256sum Essentials-*) | sed -E 's/^([0-9a-f]+) +(.*)$/- `\2`: `\1`/'
    } > "$out/notes.md"
    ls -l "$out"
}

publish() {
    local kind=()
    case $version in *-*) kind=(--prerelease) ;; esac
    # gh uploads to a hidden draft first and shows the release only when every file is there.
    gh release create "$tag" "$out"/Essentials-* "$out"/*-source.tar.gz --repo "$GITHUB_REPOSITORY" --target "$GITHUB_SHA" \
        --title "Essentials ${version/-beta/ beta }" --notes-file "$out/notes.md" "${kind[@]}"
}

case ${1:-} in
    check) check ;;
    build | publish) out=$(realpath -m "${2:?Say which folder the files are in}"); "$1" ;;
    *) sed -n '2,8p' "$0"; exit 2 ;;
esac
