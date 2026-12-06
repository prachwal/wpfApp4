#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")" && pwd)"
src="$root/src"
dist="$root/dist"
mkdir -p "$dist/dos" "$dist/win31"

export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

# 1. CPUCHECK.COM (8086)
wasm -zq -0 -mt -fo=cpucheck.obj "$src/CPUCHECK.ASM"
wlink system dos com name cpucheck.com option quiet file cpucheck.obj
cp cpucheck.com "$dist/CPUCHECK.COM"

# 2. DOS drivers (8086/8088, 286, 386)
for spec in '8086 0 CPU_86' '286 2 CPU_286' '386 2 CPU_386'; do
  read -r tag level def <<<"$spec"
  wasm -zq -"$level" -mt -d"$def" -fo="wpfm${tag}.obj" "$src/WPFMDOS.ASM"
  wlink system dos com name "wpfm${tag}.com" option quiet file "wpfm${tag}.obj"
  cp "wpfm${tag}.com" "$dist/dos/WPFM${tag}.COM"
  echo "Built DOS/WPFM${tag}.COM: $(stat -c %s "$dist/dos/WPFM${tag}.COM") bytes"
done

# 3. Windows 3.1 drivers (286, 386)
for spec in '286 2 CPU_286' '386 2 CPU_386'; do
  read -r tag level def <<<"$spec"
  wasm -zq -"$level" -ms -d"$def" -fo="wpfmw${tag}.obj" "$src/WPFMWIN.ASM"
  cat > "wpfmw${tag}.lnk" << EOF
system windows dll initinstance
name wpfmouse.drv
option quiet
option modname='MOUSE'
option description 'WpfApp4 Virtual Absolute Mouse Driver (${tag})'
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
file wpfmw${tag}.obj
EOF
  wlink @"wpfmw${tag}.lnk"
  cp wpfmouse.drv "$dist/win31/WPFM${tag}.DRV"
  echo "Built WIN31/WPFM${tag}.DRV: $(stat -c %s "$dist/win31/WPFM${tag}.DRV") bytes"
done
