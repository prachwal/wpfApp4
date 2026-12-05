#!/usr/bin/env bash
# Builds DHRY8.EXE, DHRY2.EXE, BENCH.COM and FRACTAL.EXE into OUT_DIR (default: artifacts/dos-obj/bench).
set -euo pipefail
src="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$src/../../.." && pwd)"
out="${1:-$root/artifacts/dos-obj/bench}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"

export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

wcl -zq -bt=dos -0 -ms -os -fpc -fe="$out/DHRY8.EXE" "$src/dhry/dhry_1.c" "$src/dhry/dhry_2.c"
wcl -zq -bt=dos -2 -ms -os -fpc -fe="$out/DHRY2.EXE" "$src/dhry/dhry_1.c" "$src/dhry/dhry_2.c"

as --32 -o bench.o "$src/dosbench/bench.S"
ld -m elf_i386 -Ttext=0x100 --oformat binary -o "$out/BENCH.COM" bench.o

wcc -zq -bt=dos -0 -ms -os -s -fpi87 -dFRACTAL_FIXED -dRENDER=render_soft -fo=soft.o "$src/fractal/render.c"
wcc -zq -bt=dos -0 -ms -os -s -fpi87 -dRENDER=render_x87 -fo=x87.o "$src/fractal/render.c"
wcl -zq -bt=dos -0 -ms -os -s -fpi87 -I"$src/../tui" -fe="$out/FRACTAL.EXE" \
    "$src/fractal/fractal.c" "$src/../tui/tui.c" "$src/../tui/tuitimer.c" soft.o x87.o

cp -f "$src/BENCHALL.BAT" "$out/BENCHALL.BAT"
cp -f "$src/BENCH286.BAT" "$out/BENCH286.BAT"

for f in DHRY8.EXE DHRY2.EXE BENCH.COM FRACTAL.EXE; do
    echo "$f: $(stat -c %s "$out/$f") B"
done
