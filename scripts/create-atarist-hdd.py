#!/usr/bin/env python3
"""Create an Atari ST AHDI-partitioned ACSI hard-disk image (.hd) formatted
with a GEMDOS FAT16 filesystem (C:), an AUTO/ directory, README.TXT, and
optional files injected from a ZIP archive (or nested STBOOT.zip).

No proprietary OS/driver binaries are embedded. EmuTOS 1.3 includes a built-in
ACSI driver and mounts partition 0 directly as GEMDOS drive C:.
"""

from __future__ import annotations

import argparse
import io
import math
import struct
import zipfile
from pathlib import Path

SECTOR_SIZE = 512
MAX_SECTORS = 1 << 21  # AtariStAcsiDiskImage limit (1 GiB)
AHDI_CHECKSUM_TARGET = 0x1234

README_TEXT = (
    "Atari ST ACSI hard disk (C:)\r\n"
    "Formatted as GEMDOS FAT16 (AHDI root sector checksum 0x1234).\r\n"
    "Place TOS/GEMDOS startup programs in C:\\AUTO\\.\r\n"
    "Created by scripts/create-atarist-hdd.py\r\n"
).encode("ascii")


def build_ahdi_root_sector(total_sectors: int, part_start: int = 1) -> bytes:
    if total_sectors < 2 or total_sectors > MAX_SECTORS:
        raise ValueError(f"total_sectors must be in [2, {MAX_SECTORS}], got {total_sectors}")

    sector = bytearray(SECTOR_SIZE)
    part_size = total_sectors - part_start
    part_id = b"GEM" if part_size <= 32768 else b"BGM"

    struct.pack_into(">I", sector, 0x1C2, total_sectors)
    sector[0x1C6] = 0x81  # exists (0x01) + bootable (0x80)
    sector[0x1C7:0x1CA] = part_id
    struct.pack_into(">II", sector, 0x1CA, part_start, part_size)

    word_sum = sum(struct.unpack_from(">255H", sector, 0)) & 0xFFFF
    checksum = (AHDI_CHECKSUM_TARGET - word_sum) & 0xFFFF
    struct.pack_into(">H", sector, 0x1FE, checksum)
    assert (sum(struct.unpack_from(">256H", sector, 0)) & 0xFFFF) == AHDI_CHECKSUM_TARGET
    return bytes(sector)


def _format_83(filename: str) -> tuple[bytes, bytes]:
    upper = filename.upper()
    if "." in upper:
        name, ext = upper.rsplit(".", 1)
    else:
        name, ext = upper, ""
    name = "".join(c for c in name if c.isalnum() or c in "_-")[:8]
    ext = "".join(c for c in ext if c.isalnum() or c in "_-")[:3]
    return name.ljust(8).encode("ascii"), ext.ljust(3).encode("ascii")


def _dir_entry(
    name8: bytes,
    ext3: bytes,
    attr: int,
    first_cluster: int,
    size: int,
    dos_time: int = 0x0000,
    dos_date: int = 0x2821,
) -> bytes:
    return struct.pack(
        "<8s3sB10sHHII",
        name8,
        ext3,
        attr,
        b"\x00" * 10,
        dos_time,
        dos_date,
        first_cluster & 0xFFFF,
        size,
    )


def _load_zip_files(zip_path: Path) -> list[tuple[str, bytes]]:
    files: list[tuple[str, bytes]] = []
    with zipfile.ZipFile(zip_path, "r") as zf:
        for info in zf.infolist():
            if info.is_dir():
                continue
            raw = zf.read(info)
            base = Path(info.filename).name
            if base.lower().endswith(".zip"):
                with zipfile.ZipFile(io.BytesIO(raw), "r") as inner:
                    for inner_info in inner.infolist():
                        if not inner_info.is_dir():
                            files.append((Path(inner_info.filename).name, inner.read(inner_info)))
            elif base.lower().endswith((".prg", ".tos", ".ttp", ".acc", ".txt", ".inf")):
                files.append((base, raw))
    return files


def build_fat16_partition(
    part_size_sectors: int,
    extra_files: list[tuple[str, bytes]] | None = None,
) -> dict[int, bytes]:
    sectors_per_cluster = 2
    reserved_sectors = 1
    num_fats = 2
    root_entries = 512
    root_dir_sectors = (root_entries * 32) // SECTOR_SIZE

    while True:
        est_clusters = max(1, (part_size_sectors - reserved_sectors - root_dir_sectors) // sectors_per_cluster)
        if est_clusters <= 65000:
            break
        sectors_per_cluster *= 2

    cluster_bytes = sectors_per_cluster * SECTOR_SIZE
    fat_sectors = math.ceil((est_clusters + 2) * 2 / SECTOR_SIZE)
    data_start = reserved_sectors + num_fats * fat_sectors + root_dir_sectors
    num_clusters = (part_size_sectors - data_start) // sectors_per_cluster
    if num_clusters < 4085 or num_clusters > 65524:
        raise ValueError(f"Partition cluster count {num_clusters} is outside FAT16 range (4085..65524).")

    boot = bytearray(SECTOR_SIZE)
    boot[0:2] = b"\x60\x1C"
    boot[2:8] = b"ATARIS"
    struct.pack_into("<H", boot, 0x0B, SECTOR_SIZE)
    struct.pack_into("<B", boot, 0x0D, sectors_per_cluster)
    struct.pack_into("<H", boot, 0x0E, reserved_sectors)
    struct.pack_into("<B", boot, 0x10, num_fats)
    struct.pack_into("<H", boot, 0x11, root_entries)
    struct.pack_into("<H", boot, 0x13, part_size_sectors if part_size_sectors <= 0xFFFF else 0)
    struct.pack_into("<B", boot, 0x15, 0xF8)
    struct.pack_into("<H", boot, 0x16, fat_sectors)
    struct.pack_into("<H", boot, 0x18, 17)
    struct.pack_into("<H", boot, 0x1A, 1)
    struct.pack_into("<I", boot, 0x1C, 0)
    if part_size_sectors > 0xFFFF:
        struct.pack_into("<I", boot, 0x20, part_size_sectors)
    boot[0x36:0x3E] = b"FAT16   "

    fat = bytearray(fat_sectors * SECTOR_SIZE)
    struct.pack_into("<HH", fat, 0, 0xFFF8, 0xFFFF)
    writes: dict[int, bytes] = {}
    next_cluster = 2

    def alloc_file(data: bytes) -> int:
        nonlocal next_cluster
        if not data:
            return 0
        count = math.ceil(len(data) / cluster_bytes)
        first = next_cluster
        for i in range(count):
            cur = first + i
            nxt = 0xFFFF if i == count - 1 else cur + 1
            struct.pack_into("<H", fat, cur * 2, nxt)
            chunk = bytearray(cluster_bytes)
            part = data[i * cluster_bytes:(i + 1) * cluster_bytes]
            chunk[:len(part)] = part
            writes[data_start + (cur - 2) * sectors_per_cluster] = bytes(chunk)
        next_cluster += count
        return first

    # Root directory starts with volume label + AUTO/ directory + README.TXT
    root = bytearray(root_dir_sectors * SECTOR_SIZE)
    root_idx = 0

    def add_root_entry(entry: bytes) -> None:
        nonlocal root_idx
        root[root_idx * 32:(root_idx + 1) * 32] = entry
        root_idx += 1

    add_root_entry(_dir_entry(b"ATARIST ", b"   ", 0x08, 0, 0))

    auto_cluster_id = next_cluster
    next_cluster += 1
    struct.pack_into("<H", fat, auto_cluster_id * 2, 0xFFFF)
    auto_dir = bytearray(cluster_bytes)
    auto_idx = 0

    def add_auto_entry(entry: bytes) -> None:
        nonlocal auto_idx
        auto_dir[auto_idx * 32:(auto_idx + 1) * 32] = entry
        auto_idx += 1

    add_auto_entry(_dir_entry(b".       ", b"   ", 0x10, auto_cluster_id, 0))
    add_auto_entry(_dir_entry(b"..      ", b"   ", 0x10, 0, 0))
    add_root_entry(_dir_entry(b"AUTO    ", b"   ", 0x10, auto_cluster_id, 0))

    readme_cluster = alloc_file(README_TEXT)
    add_root_entry(_dir_entry(b"README  ", b"TXT", 0x20, readme_cluster, len(README_TEXT)))

    for fname, fdata in (extra_files or []):
        n8, e3 = _format_83(fname)
        first = alloc_file(fdata)
        add_root_entry(_dir_entry(n8, e3, 0x20, first, len(fdata)))
        if fname.upper() == "STBOOT.PRG":
            first_auto = alloc_file(fdata)
            add_auto_entry(_dir_entry(n8, e3, 0x20, first_auto, len(fdata)))

    writes[data_start + (auto_cluster_id - 2) * sectors_per_cluster] = bytes(auto_dir)
    fat1_start = reserved_sectors
    fat2_start = reserved_sectors + fat_sectors
    root_start = fat2_start + fat_sectors
    writes[0] = bytes(boot)
    writes[fat1_start] = bytes(fat)
    writes[fat2_start] = bytes(fat)
    writes[root_start] = bytes(root)
    return writes


def create_image(output_path: Path, size_mb: int, extra_files: list[tuple[str, bytes]] | None = None) -> tuple[int, str]:
    if size_mb < 4 or size_mb > 1024:
        raise ValueError("size_mb must be between 4 and 1024 for FAT16")
    total_sectors = (size_mb * 1024 * 1024) // SECTOR_SIZE
    part_start = 1
    part_size = total_sectors - part_start
    root_sector = build_ahdi_root_sector(total_sectors, part_start=part_start)
    part_id = root_sector[0x1C7:0x1CA].decode("ascii")
    partition_writes = build_fat16_partition(part_size, extra_files=extra_files)

    output_path.parent.mkdir(parents=True, exist_ok=True)
    with output_path.open("wb") as fh:
        fh.seek(total_sectors * SECTOR_SIZE - 1)
        fh.write(b"\x00")
        fh.seek(0)
        fh.write(root_sector)
        for sec_offset, data in partition_writes.items():
            fh.seek((part_start + sec_offset) * SECTOR_SIZE)
            fh.write(data)

    return total_sectors, part_id


def main() -> int:
    parser = argparse.ArgumentParser(description="Create a GEMDOS FAT16 Atari ST ACSI .hd image.")
    parser.add_argument("-o", "--output", type=Path, default=Path("atarist-hdd.hd"), help="Output image path")
    parser.add_argument("-s", "--size-mb", type=int, default=16, help="Image size in MiB (4..1024, default: 16)")
    parser.add_argument("--add-zip", type=Path, action="append", default=[], help="Copy PRG/TXT/INF files from a ZIP archive onto C:")
    args = parser.parse_args()

    extra: list[tuple[str, bytes]] = []
    for zpath in args.add_zip:
        extra.extend(_load_zip_files(zpath))

    total_sectors, part_id = create_image(args.output, args.size_mb, extra_files=extra)
    names = ", ".join(name for name, _ in extra) if extra else "none"
    print(
        f"Created {args.output} ({args.size_mb} MiB, {total_sectors} sectors, "
        f"partition {part_id}/FAT16, extra files: {names}, checksum 0x{AHDI_CHECKSUM_TARGET:04X})"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
