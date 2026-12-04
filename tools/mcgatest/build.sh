#!/bin/sh
# Builds mcgatest.img (720 KB floppy, boot sector + code, 8086 only) with GNU binutils. Run in WSL:
#   wsl -e sh tools/mcgatest/build.sh [output_dir]      (default /tmp; keep the image out of the repository)
set -eu
here=$(cd "$(dirname "$0")" && pwd)
out=${1:-/tmp}
mkdir -p "$out"
out=$(cd "$out" && pwd)
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
as --32 -o "$tmp/mcgatest.o" "$here/mcgatest.S"
ld -m elf_i386 -Ttext=0x7C00 --oformat binary -o "$tmp/mcgatest.bin" "$tmp/mcgatest.o"
size=$(stat -c %s "$tmp/mcgatest.bin")
# the boot sector loads 8 more sectors, so code + data must fit in 9 sectors
[ "$size" -le 4608 ] || { echo "mcgatest.bin is $size B, more than 4608 B (boot sector + 8 loaded sectors)" >&2; exit 1; }
dd if=/dev/zero of="$out/mcgatest.img" bs=512 count=1440 2>/dev/null
dd if="$tmp/mcgatest.bin" of="$out/mcgatest.img" conv=notrunc 2>/dev/null
echo "code $size B; $out/mcgatest.img $(stat -c %s "$out/mcgatest.img") B"
xxd -s 510 -l 2 "$out/mcgatest.img"
