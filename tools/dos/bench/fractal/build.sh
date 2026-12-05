#!/usr/bin/env bash
# Buduje FRACTAL.EXE (DOS, 8086) w WSL za pomocą Open Watcom 2.
set -euo pipefail
cd "$(dirname "$0")"
export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"
work=$(mktemp -d)
trap 'rm -r -- "$work"' EXIT
src=$PWD
cd "$work"
wcc -zq -bt=dos -0 -ms -os -s -fpi87 -dFRACTAL_FIXED -dRENDER=render_soft -fo=soft.o "$src/render.c"
wcc -zq -bt=dos -0 -ms -os -s -fpi87 -dRENDER=render_x87 -fo=x87.o "$src/render.c"
wcl -zq -bt=dos -0 -ms -os -s -fpi87 -I"$src/../tui" -fe=FRACTAL.EXE "$src/fractal.c" "$src/../tui/tui.c" "$src/../tui/tuitimer.c" soft.o x87.o
cp FRACTAL.EXE "$src/FRACTAL.EXE"
echo "FRACTAL.EXE: $(stat -c %s FRACTAL.EXE) B"
