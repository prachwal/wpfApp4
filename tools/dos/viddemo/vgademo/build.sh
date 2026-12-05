#!/usr/bin/env bash
# Buduje VGADEMO.COM (16-bitowy plik .COM, tylko instrukcje 8086/8088) przy pomocy GNU binutils; wywolaj w WSL/Linuksie.
set -euo pipefail
cd "$(dirname "$0")"
as --32 -o vgademo.o vgademo.S
ld -m elf_i386 -Ttext=0x100 --oformat binary -o VGADEMO.COM vgademo.o
rm -f vgademo.o
echo "VGADEMO.COM: $(stat -c %s VGADEMO.COM) B"
