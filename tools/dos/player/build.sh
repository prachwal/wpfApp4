#!/usr/bin/env bash
# Builds PLAYER.EXE (OPL2 + Sound Blaster MOD) into OUT_DIR (default: artifacts/dos-obj/player).
set -euo pipefail
src="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$src/../../.." && pwd)"
out="${1:-$root/artifacts/dos-obj/player}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"

export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

wcl -zq -bt=dos -0 -ms -os -s -I"$src/../tui" -I"$src/mod" -fe="$out/PLAYER.EXE" \
    "$src/player.c" "$src/setup.c" "$src/trk.c" "$src/mod/modplay.c" \
    "$src/../tui/tui.c" "$src/../tui/tuitimer.c" "$src/../tui/tuifiles.c"
echo "PLAYER.EXE: $(stat -c %s "$out/PLAYER.EXE") B"
