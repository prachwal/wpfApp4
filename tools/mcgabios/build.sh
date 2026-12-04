#!/bin/sh
# Builds the MCGA option ROM (2 KB, 8086 only) with GNU binutils. Run from PowerShell (Git Bash rewrites paths):
#   wsl -e sh tools/mcgabios/build.sh [output_dir]      (default roms/ibm-mcga of this repository, which git ignores)
# Result: mcgabios-8086.bin, 55 AA, length byte 4 (blocks of 512 B), the sum of all bytes is 0 mod 256. Never commit the binary.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
out=${1:-$here/../../roms/ibm-mcga}
mkdir -p "$out"
out=$(cd "$out" && pwd)
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
as --32 -o "$tmp/mcgabios.o" "$here/mcgabios.S"
ld -m elf_i386 -Ttext=0 --oformat binary -o "$tmp/rom.bin" "$tmp/mcgabios.o"
size=$(stat -c %s "$tmp/rom.bin")
[ "$size" -eq 2048 ] || { echo "mcgabios is $size B, expected 2048 (code must end before .org 2047)" >&2; exit 1; }
sum=$(od -An -v -tu1 -N2047 "$tmp/rom.bin" | awk '{ for (i = 1; i <= NF; i++) s += $i } END { print s % 256 }')
check=$(( (256 - sum) % 256 ))
printf "\\$(printf %03o "$check")" | dd of="$tmp/rom.bin" bs=1 seek=2047 conv=notrunc 2>/dev/null
cp "$tmp/rom.bin" "$out/mcgabios-8086.bin"
echo "$out/mcgabios-8086.bin $size B, checksum byte $(printf %02X "$check")"
xxd -l 4 "$out/mcgabios-8086.bin"
