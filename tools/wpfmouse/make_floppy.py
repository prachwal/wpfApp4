#!/usr/bin/env python3
"""Creates a 1.44 MB FAT12 setup floppy image (images/boot-floppies/wpfmouse-setup.img) for WpfApp4 Virtual Mouse."""
import os
import struct
import sys

SECTOR = 512
TOTAL_SECTORS = 2880  # 1.44 MB (80 * 2 * 18)
SPC = 1
RESERVED = 1
FATS = 2
ROOT_ENTRIES = 224
SPF = 9


def make_144_floppy(path: str) -> None:
    data = bytearray(TOTAL_SECTORS * SECTOR)
    # Boot sector (BPB for 1.44 MB 3.5" floppy)
    data[0:3] = b"\xEB\x3C\x90"
    data[3:11] = b"WPFMOUSE"
    struct.pack_into("<HBHBHHBHHHIII", data, 11,
                     SECTOR, SPC, RESERVED, FATS, ROOT_ENTRIES, TOTAL_SECTORS,
                     0xF0, SPF, 18, 2, 0, 0, 0)
    data[36] = 0x00
    data[38] = 0x29
    struct.pack_into("<I", data, 39, 0x20261206)
    data[43:54] = b"WPFMOUSE   "
    data[54:62] = b"FAT12   "
    data[510:512] = b"\x55\xAA"

    # Initialize FAT1 & FAT2 media descriptor
    for copy in range(FATS):
        off = (RESERVED + copy * SPF) * SECTOR
        data[off:off + 3] = b"\xF0\xFF\xFF"

    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(data)


class Fat12Floppy:
    def __init__(self, path: str):
        self.path = path
        self.data = bytearray(open(path, "rb").read())
        self.fat_off = RESERVED * SECTOR
        self.root_off = self.fat_off + FATS * SPF * SECTOR
        self.data_off = self.root_off + ROOT_ENTRIES * 32
        self.clusters = (TOTAL_SECTORS - RESERVED - FATS * SPF - (ROOT_ENTRIES * 32) // SECTOR) // SPC

    def fat_get(self, n: int) -> int:
        pos = self.fat_off + n + n // 2
        v = struct.unpack_from("<H", self.data, pos)[0]
        return (v >> 4) if (n & 1) else (v & 0xFFF)

    def fat_set(self, n: int, val: int) -> None:
        for copy in range(FATS):
            base = self.fat_off + copy * SPF * SECTOR
            pos = base + n + n // 2
            v = struct.unpack_from("<H", self.data, pos)[0]
            v = ((v & 0x000F) | (val << 4)) if (n & 1) else ((v & 0xF000) | val)
            struct.pack_into("<H", self.data, pos, v)

    def alloc_cluster(self) -> int:
        for c in range(2, self.clusters + 2):
            if self.fat_get(c) == 0:
                self.fat_set(c, 0xFFF)
                off = self.data_off + (c - 2) * SECTOR
                self.data[off:off + SECTOR] = b"\x00" * SECTOR
                return c
        raise RuntimeError("Floppy full")

    @staticmethod
    def dos_name(name: str) -> bytes:
        base, _, ext = name.upper().partition(".")
        return base.ljust(8)[:8].encode("ascii") + ext.ljust(3)[:3].encode("ascii")

    def find_or_mkdir(self, parent_cluster: int, dirname: str) -> int:
        name11 = self.dos_name(dirname)
        start, length = (self.root_off, ROOT_ENTRIES * 32) if parent_cluster == 0 else (self.data_off + (parent_cluster - 2) * SECTOR, SECTOR)
        free_off = None
        for off in range(start, start + length, 32):
            b = self.data[off]
            if b in (0x00, 0xE5):
                if free_off is None:
                    free_off = off
                if b == 0x00:
                    break
                continue
            if self.data[off:off + 11] == name11 and (self.data[off + 11] & 0x10):
                return struct.unpack_from("<H", self.data, off + 26)[0]
        if free_off is None:
            raise RuntimeError("Directory full")
        c = self.alloc_cluster()
        d_off = self.data_off + (c - 2) * SECTOR
        # . and ..
        self.data[d_off:d_off + 11] = b".          "
        self.data[d_off + 11] = 0x10
        struct.pack_into("<H", self.data, d_off + 26, c)
        self.data[d_off + 32:d_off + 43] = b"..         "
        self.data[d_off + 43] = 0x10
        struct.pack_into("<H", self.data, d_off + 58, parent_cluster)
        self.data[free_off:free_off + 32] = b"\x00" * 32
        self.data[free_off:free_off + 11] = name11
        self.data[free_off + 11] = 0x10
        struct.pack_into("<H", self.data, free_off + 26, c)
        return c

    def write_file(self, dst_path: str, content: bytes) -> None:
        parts = dst_path.replace("\\", "/").strip("/").split("/")
        parent = 0
        for d in parts[:-1]:
            parent = self.find_or_mkdir(parent, d)
        name11 = self.dos_name(parts[-1])
        start, length = (self.root_off, ROOT_ENTRIES * 32) if parent == 0 else (self.data_off + (parent - 2) * SECTOR, SECTOR)
        free_off = None
        for off in range(start, start + length, 32):
            b = self.data[off]
            if b in (0x00, 0xE5):
                if free_off is None:
                    free_off = off
                if b == 0x00:
                    break
        if free_off is None:
            raise RuntimeError(f"Directory full for {dst_path}")
        first = 0
        prev = 0
        for i in range(0, max(1, len(content)), SECTOR):
            chunk = content[i:i + SECTOR]
            if not chunk and first != 0:
                break
            c = self.alloc_cluster()
            if first == 0:
                first = c
            else:
                self.fat_set(prev, c)
            off = self.data_off + (c - 2) * SECTOR
            self.data[off:off + len(chunk)] = chunk
            prev = c
        self.data[free_off:free_off + 32] = b"\x00" * 32
        self.data[free_off:free_off + 11] = name11
        self.data[free_off + 11] = 0x20
        struct.pack_into("<HI", self.data, free_off + 26, first, len(content))

    def save(self) -> None:
        with open(self.path, "wb") as f:
            f.write(self.data)


def main() -> None:
    here = os.path.dirname(os.path.abspath(__file__))
    repo = os.path.abspath(os.path.join(here, "..", ".."))
    out_img = os.path.join(repo, "images", "boot-floppies", "wpfmouse-setup.img")
    make_144_floppy(out_img)
    flp = Fat12Floppy(out_img)

    files = {
        "INSTALL.BAT": open(os.path.join(here, "installer", "INSTALL.BAT"), "rb").read().replace(b"\r\n", b"\n").replace(b"\n", b"\r\n"),
        "OEMSETUP.INF": open(os.path.join(here, "installer", "OEMSETUP.INF"), "rb").read().replace(b"\r\n", b"\n").replace(b"\n", b"\r\n"),
        "README.TXT": open(os.path.join(here, "installer", "README.TXT"), "rb").read().replace(b"\r\n", b"\n").replace(b"\n", b"\r\n"),
        "CPUCHECK.COM": open(os.path.join(here, "dist", "CPUCHECK.COM"), "rb").read(),
        "DOS/WPFM8086.COM": open(os.path.join(here, "dist", "dos", "WPFM8086.COM"), "rb").read(),
        "DOS/WPFM286.COM": open(os.path.join(here, "dist", "dos", "WPFM286.COM"), "rb").read(),
        "DOS/WPFM386.COM": open(os.path.join(here, "dist", "dos", "WPFM386.COM"), "rb").read(),
        "WIN31/WPFM286.DRV": open(os.path.join(here, "dist", "win31", "WPFM286.DRV"), "rb").read(),
        "WIN31/WPFM386.DRV": open(os.path.join(here, "dist", "win31", "WPFM386.DRV"), "rb").read(),
        "WIN31/OEMSETUP.INF": open(os.path.join(here, "installer", "OEMSETUP.INF"), "rb").read().replace(b"\r\n", b"\n").replace(b"\n", b"\r\n"),
    }
    for dst, content in files.items():
        flp.write_file(dst, content)
    flp.save()
    print(f"Created {out_img} ({os.path.getsize(out_img)} bytes) with {len(files)} files.")


if __name__ == "__main__":
    main()
