#!/usr/bin/env bash
# Downloads Landmark System Speed Test v2.00 (SPEEDCOM.EXE, 1990, Landmark Research International; commercial product,
# the program carries "all rights are reserved") to tools/bench/local/. The binary is NOT committed: it is only copied
# into a local, gitignored disk image. Checks SHA-256 of the archive and of the extracted program.
set -euo pipefail
cd "$(dirname "$0")"
url="https://archive.org/download/msdos_SPEED20_shareware/SPEED20.zip"
zip_sha="4f4ae631a455725d7b885928ac964010a073dc065aaf78a6e56b182de5a404e4"
exe_sha="47bd5a91c272dbcba7e9ac2693dd912d79900f9da89e671dac4be3adbf6afcc7"
tmp=$(mktemp -d)
curl -sL -o "$tmp/SPEED20.zip" "$url"
test "$(sha256sum "$tmp/SPEED20.zip" | cut -d' ' -f1)" = "$zip_sha" || { echo "SHA-256 mismatch (SPEED20.zip)"; exit 1; }
mkdir -p local
unzip -o -q -j "$tmp/SPEED20.zip" SPEEDCOM.EXE -d local
test "$(sha256sum local/SPEEDCOM.EXE | cut -d' ' -f1)" = "$exe_sha" || { echo "SHA-256 mismatch (SPEEDCOM.EXE)"; exit 1; }
rm -rf "$tmp"
echo "local/SPEEDCOM.EXE ok (gitignored)"
