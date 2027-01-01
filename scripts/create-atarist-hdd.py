#!/usr/bin/env python3
"""Create an Atari ST AHDI-partitioned ACSI hard-disk image (.hd) formatted
with a GEMDOS FAT16 filesystem (C:), an AUTO/ directory, and README.TXT.

No proprietary OS/driver binaries are embedded. EmuTOS 1.3 includes a built-in
ACSI driver and mounts partition 0 directly as GEMDOS drive C:.
"""

from __future__ import annotations

import argparse
import math
import struct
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

    # hd_siz (0x1C2): total sector count (big-endian uint32)
    struct.pack_into(">I", sector, 0x1C2, total_sectors)

    # Partition 0 entry at 0x1C6 (12 bytes): flg(1), id(3), start(4), size(4)
    sector[0x1C6] = 0x81  # exists (0x01) + bootable (0x80)
    sector[0x1C7:0x1CA] = part_id
    struct.pack_into(">II", sector, 0x1CA, part_start, part_size)

    # Adjust final uint16 BE word (0x1FE) so sum of all 256 words == 0x1234 mod 65536
    word_sum = sum(struct.unpack_from(">255H", sector, 0)) & 0xFFFF
    checksum = (AHDI_CHECKSUM_TARGET - word_sum) & 0xFFFF
    struct.pack_into(">H", sector, 0x1FE, checksum)

    final_sum = sum(struct.unpack_from(">256H", sector, 0)) & 0xFFFF
    assert final_sum == AHDI_CHECKSUM_TARGET, f"bad checksum: 0x{final_sum:04X}"
    return bytes(sector)


def _dir_entry(
    name8: bytes,
    ext3: bytes,
    attr: int,
    first_cluster: int,
    size: int,
    dos_time: int = 0x0000,
    dos_date: int = 0x2821,  # 2000-01-01
) -> bytes:
    assert len(name8) == 8 and len(ext3) == 3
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


def build_fat16_partition(part_size_sectors: int) -> dict[int, bytes]:
    """Return {sector_offset_in_partition: bytes} for a valid GEMDOS FAT16 volume."""
    sectors_per_cluster = 2
    reserved_sectors = 1
    num_fats = 2
    root_entries = 512
    root_dir_sectors = (root_entries * 32) // SECTOR_SIZE  # 32

    # Choose sectors_per_cluster so cluster count fits comfortably in FAT16 (4085..65524).
    while True:
        est_clusters = max(1, (part_size_sectors - reserved_sectors - root_dir_sectors) // sectors_per_cluster)
        if est_clusters <= 65000:
            break
        sectors_per_cluster *= 2

    fat_sectors = math.ceil((est_clusters + 2) * 2 / SECTOR_SIZE)
    data_start = reserved_sectors + num_fats * fat_sectors + root_dir_sectors
    data_sectors = part_size_sectors - data_start
    num_clusters = data_sectors // sectors_per_cluster
    if num_clusters < 4085 or num_clusters > 65524:
        raise ValueError(f"Partition cluster count {num_clusters} is outside FAT16 range (4085..65524).")

    # Boot sector / BPB (standard GEMDOS / DOS little-endian fields)
    boot = bytearray(SECTOR_SIZE)
    boot[0:2] = b"\x60\x1C"  # BRA.S +0x1C (benign 68000 jump past BPB)
    boot[2:8] = b"ATARIS"
    struct.pack_into("<H", boot, 0x0B, SECTOR_SIZE)
    struct.pack_into("<B", boot, 0x0D, sectors_per_cluster)
    struct.pack_into("<H", boot, 0x0E, reserved_sectors)
    struct.pack_into("<B", boot, 0x10, num_fats)
    struct.pack_into("<H", boot, 0x11, root_entries)
    struct.pack_into("<H", boot, 0x13, part_size_sectors if part_size_sectors <= 0xFFFF else 0)
    struct.pack_into("<B", boot, 0x15, 0xF8)  # fixed disk
    struct.pack_into("<H", boot, 0x16, fat_sectors)
    struct.pack_into("<H", boot, 0x18, 17)    # sectors per track
    struct.pack_into("<H", boot, 0x1A, 1)     # heads
    struct.pack_into("<I", boot, 0x1C, 0)     # hidden sectors
    if part_size_sectors > 0xFFFF:
        struct.pack_into("<I", boot, 0x20, part_size_sectors)
    # Non-executable boot sector (does not match 0x1234 checksum), so TOS/EmuTOS
    # mounts C: cleanly without executing empty boot code.
    boot[0x36:0x3E] = b"FAT16   "

    # Build FAT16 table (first 2 entries reserved, cluster 2 = AUTO/, cluster 3 = README.TXT)
    fat = bytearray(fat_sectors * SECTOR_SIZE)
    struct.pack_into("<HHHH", fat, 0, 0xFFF8, 0xFFFF, 0xFFFF, 0xFFFF)

    # Root directory: volume label, AUTO/ directory (cluster 2), README.TXT (cluster 3)
    root = bytearray(root_dir_sectors * SECTOR_SIZE)
    root[0:32] = _dir_entry(b"ATARIST ", b"   ", 0x08, 0, 0)
    root[32:64] = _dir_entry(b"AUTO    ", b"   ", 0x10, 2, 0)
    root[64:96] = _dir_entry(b"README  ", b"TXT", 0x20, 3, len(README_TEXT))

    # Cluster 2: AUTO/ directory containing '.' and '..'
    auto_cluster = bytearray(sectors_per_cluster * SECTOR_SIZE)
    auto_cluster[0:32] = _dir_entry(b".       ", b"   ", 0x10, 2, 0)
    auto_cluster[32:64] = _dir_entry(b"..      ", b"   ", 0x10, 0, 0)

    # Cluster 3: README.TXT
    readme_cluster = bytearray(sectors_per_cluster * SECTOR_SIZE)
    readme_cluster[:len(README_TEXT)] = README_TEXT

    fat1_start = reserved_sectors
    fat2_start = reserved_sectors + fat_sectors
    root_start = fat2_start + fat_sectors
    cluster2_start = data_start
    cluster3_start = data_start + sectors_per_cluster

    return {
        0: bytes(boot),
        fat1_start: bytes(fat),
        fat2_start: bytes(fat),
        root_start: bytes(root),
        cluster2_start: bytes(auto_cluster),
        cluster3_start: bytes(readme_cluster),
    }


def create_image(output_path: Path, size_mb: int) -> tuple[int, str]:
    if size_mb < 4 or size_mb > 1024:
        raise ValueError("size_mb must be between 4 and 1024 for FAT16")
    total_sectors = (size_mb * 1024 * 1024) // SECTOR_SIZE
    part_start = 1
    part_size = total_sectors - part_start
    root_sector = build_ahdi_root_sector(total_sectors, part_start=part_start)
    part_id = root_sector[0x1C7:0x1CA].decode("ascii")
    partition_writes = build_fat16_partition(part_size)

    output_path.parent.mkdir(parents=True, exist_ok=True)
    with output_path.open("wb") as fh:
        # Allocate full image size cleanly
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
    args = parser.parse_args()

    total_sectors, part_id = create_image(args.output, args.size_mb)
    print(
        f"Created {args.output} ({args.size_mb} MiB, {total_sectors} sectors, "
        f"partition {part_id}/FAT16, AUTO/ + README.TXT, checksum 0x{AHDI_CHECKSUM_TARGET:04X})"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
