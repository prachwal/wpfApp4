#!/usr/bin/env bash
# Buduje wykonywalne testy DOS napisane w C; uruchom w WSL z Open Watcom.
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

# The high-rate Covox interrupt routine is assembly; the test application is C.
wasm -zq -0 -ms -fo=covisr.obj covisr.asm
wcl -zq -bt=dos -0 -ms -os -s -I../tui -fe=COVOXTEST.EXE covoxtest.c covisr.obj ../tui/tui.c ../tui/tuitimer.c
rm -f ./*.o ./*.obj ../tui/*.o
echo "COVOXTEST.EXE: $(stat -c %s COVOXTEST.EXE) B"

# 32-bit C test; the DOS/4GW loader is supplied separately by the 386 image builder.
wcl386 -zq -l=dos4g -os -s -fe=DOS4GWRT.EXE DOS4GWRT.C
rm -f ./*.o ./*.obj ./*.err ../tui/*.o
echo "DOS4GWRT.EXE: $(stat -c %s DOS4GWRT.EXE) B"

# 386 acceptance programs used by the reproducible FreeDOS 386 disks.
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

repo_root="$(cd ../.. && pwd)"
venv="$repo_root/.tmp-dos-build-venv"
python3 -m venv "$venv"
if ! "$venv/bin/python" -c 'import keystone' >/dev/null 2>&1; then
  "$venv/bin/pip" -q install -r requirements-emsrt.txt
fi
"$venv/bin/python" build_emsrt.py
