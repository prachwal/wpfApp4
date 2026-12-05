#!/usr/bin/env bash
# Builds TUIDEMO.EXE into OUT_DIR (default: artifacts/dos-obj/tui).
set -euo pipefail
src="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$src/../../.." && pwd)"
out="${1:-$root/artifacts/dos-obj/tui}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"

export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

wcl -zq -bt=dos -0 -ms -os -s -fe="$out/TUIDEMO.EXE" "$src/tuidemo.c" "$src/tui.c" "$src/tuitimer.c" "$src/tuifiles.c"
echo "TUIDEMO.EXE: $(stat -c %s "$out/TUIDEMO.EXE") B"
