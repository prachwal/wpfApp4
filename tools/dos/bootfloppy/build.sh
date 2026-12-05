#!/usr/bin/env bash
# Packages standalone bootable DOS-less floppy images from staged .COM files.
# Usage: bash tools/dos/bootfloppy/build.sh <tree_dir> <floppy_out_dir>
set -euo pipefail

if [[ $# -lt 2 ]]; then
  echo "Usage: bash $0 <tree_dir> <floppy_out_dir>" >&2
  exit 1
fi

here="$(cd "$(dirname "$0")" && pwd)"
tree_dir="$(cd "$1" && pwd)"
mkdir -p "$2"
out_dir="$(cd "$2" && pwd)"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

as --32 -o "$tmp/bootcom.o" "$here/bootcom.S"
ld -m elf_i386 -Ttext=0x7C00 --oformat binary -o "$tmp/bootcom.bin" "$tmp/bootcom.o"

boot_size="$(stat -c %s "$tmp/bootcom.bin")"
if [[ "$boot_size" -ne 512 ]]; then
  echo "ERROR: bootcom.bin must be 512 bytes, got $boot_size" >&2
  exit 1
fi

sig="$(od -An -tx1 -j 510 -N 2 "$tmp/bootcom.bin" | tr -d ' \n')"
if [[ "$sig" != "55aa" ]]; then
  echo "ERROR: bootcom.bin missing 55aa signature (got $sig)" >&2
  exit 1
fi

make_floppy() {
  local img_name="$1"
  local total_sectors="$2"
  local spt="$3"
  local com_rel="$4"

  local com_path="$tree_dir/$com_rel"
  if [[ ! -f "$com_path" ]]; then
    echo "ERROR: missing staged .COM file: $com_path" >&2
    exit 1
  fi

  local com_size sectors_to_load
  com_size="$(stat -c %s "$com_path")"
  sectors_to_load="$(( (com_size + 511) / 512 ))"
  if [[ "$sectors_to_load" -lt 1 ]]; then
    sectors_to_load=1
  fi
  if [[ "$sectors_to_load" -gt 127 ]]; then
    echo "ERROR: $com_rel ($com_size B) exceeds 127 sectors" >&2
    exit 1
  fi
  if [[ $((sectors_to_load + 1)) -gt "$total_sectors" ]]; then
    echo "ERROR: $com_rel ($sectors_to_load sectors) exceeds $img_name ($total_sectors sectors)" >&2
    exit 1
  fi

  local img_path="$out_dir/$img_name"
  dd if=/dev/zero of="$img_path" bs=512 count="$total_sectors" status=none
  dd if="$tmp/bootcom.bin" of="$img_path" bs=512 count=1 conv=notrunc status=none
  printf "\\$(printf '%03o' "$sectors_to_load")\\$(printf '%03o' "$spt")" | \
    dd of="$img_path" bs=1 seek=508 count=2 conv=notrunc status=none
  dd if="$com_path" of="$img_path" bs=512 seek=1 conv=notrunc status=none

  echo "bootfloppy: $img_name ($((total_sectors * 512 / 1024)) KB, spt=$spt, $com_rel=${com_size}B -> $sectors_to_load sectors)"
}

make_floppy "cgademo.img"  720  9  "WPFAPP/VIDEO/CGADEMO.COM"
make_floppy "vgademo.img"  2880 18 "WPFAPP/VIDEO/VGADEMO.COM"
make_floppy "dosbench.img" 720  9  "WPFAPP/TEST/BENCH.COM"
