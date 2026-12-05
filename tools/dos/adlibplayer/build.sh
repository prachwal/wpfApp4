#!/usr/bin/env bash
# Buduje PLAYER.EXE (DOS, 8086) Open Watcom 2 z biblioteka TUI (tools/tui); wywolaj w WSL/Linuksie. Kompilator: ~/watcom (tools/fetch-watcom.sh lub reczny rozpakunek ow-snapshot.tar.xz).
set -euo pipefail
cd "$(dirname "$0")"
export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"
wcl -zq -bt=dos -0 -ms -os -s -I../tui -I../modplayer -fe=PLAYER.EXE player.c setup.c trk.c ../modplayer/modplay.c ../tui/tui.c ../tui/tuitimer.c ../tui/tuifiles.c
rm -f trk.o player.o setup.o modplay.o tui.o tuitimer.o tuifiles.o
echo "PLAYER.EXE: $(stat -c %s PLAYER.EXE) B"
python3 make-tune.py
python3 make-tracker-tunes.py
python3 ../modplayer/make-mod.py
