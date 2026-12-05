#!/usr/bin/env bash
# Builds VIDDEMO.EXE, CGADEMO.COM and VGADEMO.COM into OUT_DIR (default: artifacts/dos-obj/viddemo).
set -euo pipefail
src="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$src/../../.." && pwd)"
out="${1:-$root/artifacts/dos-obj/viddemo}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"

export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

wcl -zq -bt=dos -0 -ms -os -s -fe="$out/VIDDEMO.EXE" "$src/viddemo.c"

as --32 -o cgademo.o "$src/cgademo/cgademo.S"
ld -m elf_i386 -Ttext=0x100 --oformat binary -o "$out/CGADEMO.COM" cgademo.o

as --32 -o vgademo.o "$src/vgademo/vgademo.S"
ld -m elf_i386 -Ttext=0x100 --oformat binary -o "$out/VGADEMO.COM" vgademo.o

for f in VIDDEMO.EXE CGADEMO.COM VGADEMO.COM; do
    echo "$f: $(stat -c %s "$out/$f") B"
done
