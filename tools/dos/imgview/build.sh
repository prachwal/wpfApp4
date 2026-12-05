#!/usr/bin/env bash
# Builds IMGVIEW.EXE (DOS 8086, libpng + zlib) into OUT_DIR (default: artifacts/dos-obj/imgview).
set -euo pipefail
src="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$src/../../.." && pwd)"
out="${1:-$root/artifacts/dos-obj/imgview}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"

export WATCOM="${WATCOM:-$HOME/watcom}"
export PATH="$WATCOM/binl64:$PATH"
export INCLUDE="$WATCOM/h"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

curl -fsSL https://codeload.github.com/pnggroup/libpng/tar.gz/refs/tags/v1.6.59 -o png.tgz
curl -fsSL https://codeload.github.com/madler/zlib/tar.gz/refs/tags/v1.4 -o zlib.tgz
sha256sum -c <<'EOF'
2540302a1844ad2b2b501977abecfa850f265f97b78f065a712ab4074a89f5b5  png.tgz
4331355048e286908260fdbeaa0b8cf75ceaf2907c75855a093a6487c7032aaa  zlib.tgz
EOF
tar -xzf png.tgz
tar -xzf zlib.tgz
(
    cd libpng-1.6.59
    awk -f scripts/options.awk out=options.tmp version=search pngconf.h scripts/pnglibconf.dfa
    awk -f scripts/options.awk out=pnglibconf.c options.tmp
    cpp -I../zlib-1.4 -DPNG_NO_WRITE -DPNG_NO_READ_iCCP -DPNG_NO_READ_TEXT \
        -DPNG_USER_CHUNK_MALLOC_MAX=32768 pnglibconf.c > pnglibconf.pre
    awk -f scripts/dfn.awk out=pnglibconf.h pnglibconf.pre
    sed -i 's/PNG_LSL(1U,(d))/PNG_LSL(1UL,(d))/' pngrutil.c
)

wcl -zq -bt=dos -0 -ml -os -s -k8192 -w3 -dPNG_SMALL_SIZE_T -fe="$out/IMGVIEW.EXE" \
    -Ilibpng-1.6.59 -Izlib-1.4 "$src/dos.c" "$src/dos-video.c" \
    libpng-1.6.59/{png,pngerror,pngget,pngmem,pngread,pngrio,pngrtran,pngrutil,pngset,pngtrans}.c \
    zlib-1.4/{adler32,crc32,inffast,inflate,inftrees,zutil}.c
echo "IMGVIEW.EXE: $(stat -c %s "$out/IMGVIEW.EXE") B"
