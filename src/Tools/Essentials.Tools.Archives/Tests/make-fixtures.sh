#!/bin/bash
# Makes real archives with other people's programs, so the engine isn't only tested against itself.
#   apt-get install -y rar 7zip zstd genisoimage arj cabextract wimtools cpio
#   make-fixtures.sh <empty folder>
set -euo pipefail
export LC_ALL=C.UTF-8
out=$(realpath "$1"); here=$(dirname "$(realpath "$0")"); work=$(mktemp -d); cd "$work"
mkdir -p "tree/sub folder/deep" tree/empty
echo "hello" > tree/hello.txt
printf 'grüße 日本語 😀' > "tree/sub folder/ünï 日本.txt"
head -c 3000000 /dev/urandom > "tree/sub folder/deep/random.bin"
head -c 2000000 /dev/zero > tree/zeros.bin
: > tree/zero-length.txt
find tree -exec touch -d '2024-03-10 12:00:00 UTC' {} +
(cd tree && find . -type f -exec sha256sum {} + | sort -k2) > "$out/expected.sha256"
q() { "$@" >/dev/null 2>&1 || { echo "failed: $*"; exit 1; }; }
q rar a -r "$out/plain.rar" tree
q rar a -r -s "$out/solid.rar" tree
q rar a -r -ppass "$out/pass.rar" tree
q rar a -r -hppass "$out/hidden.rar" tree
q rar a -r -v1m "$out/set.rar" tree
q 7z a "$out/plain.7z" tree
q 7z a -ppass "$out/pass.7z" tree
q 7z a -ppass -mhe=on "$out/hidden.7z" tree
q 7z a -v1m "$out/split.7z" tree
q 7z a "$out/plain.zip" tree
q 7z a -ppass "$out/legacy-pass.zip" tree
q 7z a -ppass -mem=AES256 "$out/aes-pass.zip" tree
q 7z a -v1m "$out/split.zip" tree
tar cf "$out/plain.tar" tree
tar czf "$out/plain.tar.gz" tree; cp "$out/plain.tar.gz" "$out/short.tgz"
tar cjf "$out/plain.tar.bz2" tree; tar cJf "$out/plain.tar.xz" tree; tar --zstd -cf "$out/plain.tar.zst" tree
q genisoimage -J -r -o "$out/plain.iso" tree
q wimcapture tree "$out/plain.wim"
find tree | cpio -o -H newc > "$out/plain.cpio" 2>/dev/null
gzip -c tree/hello.txt > "$out/hello.txt.gz"
cp "$out/plain.rar" "$out/really-a-rar.zip"
mkdir links; echo data > links/real.txt; ln links/real.txt links/hard.txt; ln -s /etc/passwd links/soft.txt; ln -s / links/root
echo upper > links/README; echo lower > links/readme
tar cf "$out/links.tar" links
7z a -snl "$out/links.zip" links >/dev/null 2>&1; 7z a -snl "$out/links.7z" links >/dev/null 2>&1
head -c 2000000 "$out/plain.7z" > "$out/truncated.7z"
head -c 2000000 "$out/plain.zip" > "$out/truncated.zip"
head -c 2000000 "$out/plain.tar.gz" > "$out/truncated.tar.gz"
python3 -I "$here/make-hostile.py" "$out"
rm -rf "$work"
