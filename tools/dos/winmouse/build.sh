#!/usr/bin/env bash
set -euo pipefail
src="$(cd "$(dirname "$0")" && pwd)"
export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

wasm -zq -2 -ms -fo=wpfmouse.obj "$src/WPFMOUSE.ASM"

cat > wpfmouse.lnk << 'EOF'
system windows dll initinstance
name wpfmouse.drv
option quiet
option modname='MOUSE'
option description 'WpfApp4 Virtual Absolute Mouse Driver'
segment '_TEXT' preload fixed
segment '_DATA' preload fixed shared
export Inquire.1
export Enable.2
export Disable.3
export MouseGetIntVect.4
export GetSetMouseData.5
export CplApplet.6
export PowerEventProc.7
export WEP.8 resident
file wpfmouse.obj
EOF

wlink @wpfmouse.lnk
cp wpfmouse.drv "$src/WPFMOUSE.DRV"
echo "Built WPFMOUSE.DRV: $(stat -c %s "$src/WPFMOUSE.DRV") bytes"
