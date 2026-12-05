#!/usr/bin/env bash
# Buduje BENCH.COM (16-bitowy plik .COM, tylko instrukcje 8086/8088 + 8087) przy pomocy GNU binutils; wywolaj w WSL/Linuksie.
set -euo pipefail
cd "$(dirname "$0")"
as --32 -o bench.o bench.S
ld -m elf_i386 -Ttext=0x100 --oformat binary -o BENCH.COM bench.o
rm -f bench.o
size=$(stat -c %s BENCH.COM)
echo "BENCH.COM: $size B"
