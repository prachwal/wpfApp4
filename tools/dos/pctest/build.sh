#!/usr/bin/env bash
# Builds all DOS test programs in tools/dos/pctest (Open Watcom in WSL).
set -euo pipefail
cd "$(dirname "$0")"
export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"

for n in comtest lpttest gametest adlibtest mousetest sbtest; do
  out="${n^^}.EXE"
  wcl -zq -bt=dos -0 -ms -os -s -I../tui -fe="$out" "$n.c" ../tui/tui.c ../tui/tuitimer.c
  rm -f ./*.o ../tui/*.o
  echo "$out: $(stat -c %s "$out") B"
done

wasm -zq -0 -ms -fo=covisr.obj covisr.asm
wcl -zq -bt=dos -0 -ms -os -s -I../tui -fe=COVOXTEST.EXE covoxtest.c covisr.obj ../tui/tui.c ../tui/tuitimer.c
rm -f ./*.o ./*.obj ../tui/*.o
echo "COVOXTEST.EXE: $(stat -c %s COVOXTEST.EXE) B"

wcl386 -zq -l=dos4g -os -s -fe=DOS4GWRT.EXE DOS4GWRT.C
rm -f ./DOS4GWRT.obj ./*.err
echo "DOS4GWRT.EXE: $(stat -c %s DOS4GWRT.EXE) B"

for spec in 'R386 3' 'PM386 2' 'PAGING 2' 'V86 2' 'FPU387 3'; do
  read -r name level <<<"$spec"
  lower="${name,,}"
  flags=()
  [[ "$name" == FPU387 ]] && flags=(-fpi87)
  wasm -zq -"$level" -ms "${flags[@]}" -fo="$lower.obj" "$name.ASM"
  wcl -zq -bt=dos -"$level" -ms -os -s -fe="$name.EXE" "$lower.obj"
  rm -f "$lower.obj" ./*.err
  echo "$name.EXE: $(stat -c %s "$name.EXE") B"
done
