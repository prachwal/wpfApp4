#!/usr/bin/env bash
# Buduje VIDDEMO.EXE (dema kart CGA, MDA, EGA): C, Open Watcom (-0 -ms), DOS 8086. Wywolaj w WSL/Linuksie (kompilator: ~/watcom).
set -euo pipefail
cd "$(dirname "$0")"
export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"
wcl -zq -bt=dos -0 -ms -os -s -fe=VIDDEMO.EXE viddemo.c
rm -f ./*.o
echo "VIDDEMO.EXE: $(stat -c %s VIDDEMO.EXE) B"
