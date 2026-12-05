#!/usr/bin/env bash
# Buduje CGADEMO.COM (16-bitowy plik .COM, tylko instrukcje 8086/8088) przy pomocy GNU binutils; wywolaj w WSL/Linuksie.
set -euo pipefail
cd "$(dirname "$0")"
as --32 -o cgademo.o cgademo.S
ld -m elf_i386 -Ttext=0x100 --oformat binary -o CGADEMO.COM cgademo.o
rm -f cgademo.o
echo "CGADEMO.COM: $(stat -c %s CGADEMO.COM) B"
