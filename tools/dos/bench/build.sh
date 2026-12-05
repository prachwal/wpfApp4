#!/usr/bin/env bash
# Builds the DOS benchmarks in tools/bench for the disk image: Open Watcom 16-bit DOS (run in WSL: wsl -d Ubuntu-26.04).
#   DHRY8.EXE   Dhrystone 2.1 (Weicker, public domain), 8086/8088 code (-0)
#   DHRY2.EXE   same sources, 80286 code (-2): only for AT-class machines
# Results: *.EXE beside this file. Copy to the image with tools/make-xt-hdd.py (the BENCH folder).
set -euo pipefail
cd "$(dirname "$0")/dhry"
export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"
wcl -zq -bt=dos -0 -ms -os -fpc -fe=../DHRY8.EXE dhry_1.c dhry_2.c
wcl -zq -bt=dos -2 -ms -os -fpc -fe=../DHRY2.EXE dhry_1.c dhry_2.c
rm -f ./*.o ./*.obj ./*.err
cd ..
for f in DHRY8.EXE DHRY2.EXE; do echo "$f: $(stat -c %s "$f") B"; done
