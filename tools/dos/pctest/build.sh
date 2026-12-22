#!/usr/bin/env bash
# Builds all DOS test programs in tools/dos/pctest into OUT_DIR (default: artifacts/dos-obj/pctest).
set -euo pipefail
src="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$src/../../.." && pwd)"
out="${1:-$root/artifacts/dos-obj/pctest}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"

export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

for name in PMODE PMODE2; do
  wasm -zq -2p -ms -fo="$name.obj" "$src/$name.ASM"
  wlink system dos name "$out/$name.EXE" file "$name.obj"
  echo "$name.EXE: $(stat -c %s "$out/$name.EXE") B"
done

for name in A20TEST CMOSDUMP KBCTEST XMSTEST ATBIOS AT89; do
  wasm -zq -2 -ms -i="$src" -fo="$name.obj" "$src/$name.ASM"
  wlink system dos name "$out/$name.EXE" file "$name.obj"
done

for n in comtest lpttest gametest adlibtest mousetest sbtest; do
  exe="${n^^}.EXE"
  wcl -zq -bt=dos -0 -ms -os -s -I"$src/../tui" -fe="$out/$exe" \
      "$src/$n.c" "$src/../tui/tui.c" "$src/../tui/tuitimer.c"
  echo "$exe: $(stat -c %s "$out/$exe") B"
done

wasm -zq -0 -ms -fo=covisr.obj "$src/covisr.asm"
wcl -zq -bt=dos -0 -ms -os -s -I"$src/../tui" -fe="$out/COVOXTEST.EXE" \
    "$src/covoxtest.c" covisr.obj "$src/../tui/tui.c" "$src/../tui/tuitimer.c"
echo "COVOXTEST.EXE: $(stat -c %s "$out/COVOXTEST.EXE") B"

wcl386 -zq -l=dos4g -os -s -fe="$out/DOS4GWRT.EXE" "$src/DOS4GWRT.C"
echo "DOS4GWRT.EXE: $(stat -c %s "$out/DOS4GWRT.EXE") B"

for spec in 'R386 3' 'PM386 2' 'PAGING 2' 'V86 2' 'FPU387 3'; do
  read -r name level <<<"$spec"
  lower="${name,,}"
  flags=()
  [[ "$name" == FPU387 ]] && flags=(-fpi87)
  wasm -zq -"$level" -ms "${flags[@]}" -fo="$lower.obj" "$src/$name.ASM"
  wcl -zq -bt=dos -"$level" -ms -os -s -fe="$out/$name.EXE" "$lower.obj"
  echo "$name.EXE: $(stat -c %s "$out/$name.EXE") B"
done
