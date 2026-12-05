#!/usr/bin/env bash
# Buduje TUIDEMO.EXE (DOS, 8086) Open Watcom 2; wywolaj w WSL/Linuksie. Kompilator: ~/watcom.
# Wzor dla innych programow: wcl ... -I../tui program.c ../tui/tui.c ../tui/tuitimer.c [../tui/tuifiles.c]
set -euo pipefail
cd "$(dirname "$0")"
export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"
wcl -zq -bt=dos -0 -ms -os -s -fe=TUIDEMO.EXE tuidemo.c tui.c tuitimer.c tuifiles.c
rm -f *.o
echo "TUIDEMO.EXE: $(stat -c %s TUIDEMO.EXE) B"
