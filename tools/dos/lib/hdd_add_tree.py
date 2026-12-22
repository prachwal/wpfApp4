#!/usr/bin/env python3
"""Kopiuje katalogi z hosta do (pod)katalogow na obrazie dysku FAT12/16 z MBR (np. images/ibm-pc-5150/freedos-hdd-10mb.img), tworzac brakujace katalogi.

    python tools/hdd-add-tree.py images/ibm-pc-5150/freedos-hdd-10mb.img "MUSIC/KEEN=C:/muzyka/Commander Keen" PLAYER.EXE=tools/adlibplayer/PLAYER.EXE
    python tools/hdd-add-tree.py obraz.img --partition 2 "DANE/PLIK.TXT=C:/tmp/plik.txt"

Argument to CEL=ZRODLO: ZRODLO moze byc plikiem (CEL = sciezka pliku na obrazie) albo katalogiem (CEL = katalog na obrazie, kopiowane sa jego pliki).
--partition N: numer wpisu MBR 1-4; 0 (domyslnie) = pierwsza partycja FAT12/FAT16. Obslugiwane typy MBR: 01, 04, 06, 0E (FAT32 nie jest obslugiwany).
Dlugie nazwy hosta sa skracane do 8.3 (wielkie litery, bez spacji i znakow specjalnych, kolizje dostaja ~N). Istniejace pliki sa zastepowane.
Bledy (zla partycja, brak miejsca, pelny katalog glowny, brakujace zrodlo) konczy komunikatem i kodem 1; obraz nie jest wtedy zapisywany.
"""
import argparse
import os
import re
import struct
import sys

SECTOR = 512
PARTITION_TABLE = 0x1BE
FAT_TYPES = (0x01, 0x04, 0x06, 0x0E)


class Fat:
    def __init__(self, path, partition=0):
        self.path = path
        with open(path, "rb") as image:
            self.data = bytearray(image.read())
        d = self.data
        if d[0x1FE:0x200] != b"\x55\xAA":
            sys.exit("Brak tablicy partycji MBR (sygnatura 55AA na koncu sektora 0).")
        entries = []
        for index in range(4):
            entry = PARTITION_TABLE + index * 16
            sectors = struct.unpack_from("<I", d, entry + 12)[0]
            if d[entry + 4] != 0 and sectors > 0:
                entries.append((index + 1, d[entry + 4], struct.unpack_from("<I", d, entry + 8)[0]))
        if partition == 0:
            chosen = next((e for e in entries if e[1] in FAT_TYPES), None)
            if chosen is None:
                sys.exit("Brak partycji FAT12/FAT16 w tablicy MBR (obslugiwane typy: 01, 04, 06, 0E).")
        else:
            chosen = next((e for e in entries if e[0] == partition), None)
            if chosen is None:
                present = ", ".join(str(number) for number, _, _ in entries) or "brak"
                sys.exit(f"Brak partycji {partition} w tablicy MBR (niepuste wpisy: {present}).")
            if chosen[1] not in FAT_TYPES:
                sys.exit(f"Partycja {partition} ma typ 0x{chosen[1]:02X}, nieobslugiwany (obslugiwane: FAT12/FAT16, typy 01, 04, 06, 0E).")
        self.partition = chosen[0]
        self.start = chosen[2] * SECTOR
        bps, self.spc, reserved, self.fats, self.root_entries, total16, _, self.spf = struct.unpack_from("<HBHBHHBH", d, self.start + 11)
        if bps != SECTOR:
            sys.exit("Obslugiwane tylko sektory 512 B.")
        self.fat_off = self.start + reserved * SECTOR
        self.root_off = self.fat_off + self.fats * self.spf * SECTOR
        root_len = self.root_entries * 32
        self.data_off = self.root_off + root_len
        self.cluster_bytes = self.spc * SECTOR
        total = total16 or struct.unpack_from("<I", d, self.start + 32)[0]
        self.clusters = (total - reserved - self.fats * self.spf - root_len // SECTOR) // self.spc
        self.fat16 = self.clusters >= 4085
        self.eoc = 0xFFF8 if self.fat16 else 0xFF8
        # wpis konca lancucha zapisywany w FAT: w FAT16 0xFFF to numer klastra, wiec marker to 0xFFFF
        self.eoc_mark = 0xFFFF if self.fat16 else 0xFFF

    def fat_get(self, n):
        if self.fat16:
            return struct.unpack_from("<H", self.data, self.fat_off + n * 2)[0]
        v = struct.unpack_from("<H", self.data, self.fat_off + n + n // 2)[0]
        return v >> 4 if n & 1 else v & 0xFFF

    def fat_set(self, n, value):
        for copy in range(self.fats):
            base = self.fat_off + copy * self.spf * SECTOR
            if self.fat16:
                struct.pack_into("<H", self.data, base + n * 2, value)
                continue
            pos = base + n + n // 2
            v = struct.unpack_from("<H", self.data, pos)[0]
            v = (v & 0x000F) | (value << 4) if n & 1 else (v & 0xF000) | value
            struct.pack_into("<H", self.data, pos, v)

    def chain(self, cluster):
        out = []
        while 2 <= cluster < self.eoc:
            out.append(cluster)
            cluster = self.fat_get(cluster)
        return out

    def free_clusters(self, count):
        if count <= 0:
            return []
        free = []
        for n in range(2, self.clusters + 2):
            if self.fat_get(n) == 0:
                free.append(n)
                if len(free) == count:
                    return free
        sys.exit("Za malo wolnego miejsca na obrazie.")

    def write_chain(self, content, reuse=()):
        need = max(1, -(-len(content) // self.cluster_bytes))
        free = self.free_clusters(need)
        for index, cluster in enumerate(free):
            self.fat_set(cluster, free[index + 1] if index + 1 < len(free) else self.eoc_mark)
            chunk = content[index * self.cluster_bytes:(index + 1) * self.cluster_bytes].ljust(self.cluster_bytes, b"\0")
            pos = self.data_off + (cluster - 2) * self.cluster_bytes
            self.data[pos:pos + self.cluster_bytes] = chunk
        return free[0], need

    # katalog = lista (offset wpisu) w korzeniu albo w lancuchu klastrow
    def entry_offsets(self, dir_cluster):
        if dir_cluster == 0:
            return [self.root_off + i * 32 for i in range(self.root_entries)]
        return [self.data_off + (c - 2) * self.cluster_bytes + i * 32 for c in self.chain(dir_cluster) for i in range(self.cluster_bytes // 32)]

    def find(self, dir_cluster, short):
        for off in self.entry_offsets(dir_cluster):
            if self.data[off] == 0:
                return None
            if self.data[off] != 0xE5 and bytes(self.data[off:off + 11]) == short:
                return off
        return None

    def free_slot(self, dir_cluster):
        for off in self.entry_offsets(dir_cluster):
            if self.data[off] in (0, 0xE5):
                return off
        if dir_cluster == 0:
            sys.exit("Katalog glowny jest pelny.")
        last = self.chain(dir_cluster)[-1]  # rozszerz katalog o klaster
        (new,) = self.free_clusters(1)
        self.fat_set(last, new)
        self.fat_set(new, self.eoc_mark)
        pos = self.data_off + (new - 2) * self.cluster_bytes
        self.data[pos:pos + self.cluster_bytes] = bytes(self.cluster_bytes)
        return pos

    def free_file(self, off):
        for cluster in self.chain(struct.unpack_from("<H", self.data, off + 26)[0]):
            self.fat_set(cluster, 0)

    def mkdir(self, parent, short):
        off = self.find(parent, short)
        if off is not None:
            return struct.unpack_from("<H", self.data, off + 26)[0]
        slot = self.free_slot(parent)
        (cluster,) = self.free_clusters(1)
        self.fat_set(cluster, self.eoc_mark)
        block = bytearray(self.cluster_bytes)
        block[0:32] = b".          " + bytes([0x10]) + bytes(10) + struct.pack("<HHHI", 0, 0x5A21, cluster, 0)
        block[32:64] = b"..         " + bytes([0x10]) + bytes(10) + struct.pack("<HHHI", 0, 0x5A21, parent, 0)
        pos = self.data_off + (cluster - 2) * self.cluster_bytes
        self.data[pos:pos + self.cluster_bytes] = block
        self.data[slot:slot + 32] = short + bytes([0x10]) + bytes(10) + struct.pack("<HHHI", 0, 0x5A21, cluster, 0)
        return cluster

    def put_file(self, parent, short, content):
        off = self.find(parent, short)
        if off is not None:
            self.free_file(off)
            slot = off
        else:
            slot = self.free_slot(parent)
        first, _ = self.write_chain(content) if content else (0, 0)
        self.data[slot:slot + 32] = short + bytes([0x20]) + bytes(10) + struct.pack("<HHHI", 0, 0x5A21, first, len(content))  # 2025-01-01

    def save(self):
        with open(self.path, "wb") as image:
            image.write(self.data)


def short_name(name, used, directory=False):
    base, dot, ext = name.upper().rpartition(".") if "." in name and not directory else (name.upper(), "", "")
    clean = lambda s: re.sub(r"[^A-Z0-9_$~!#%&\-{}()@'`^]", "", s)
    base, ext = clean(base) or "FILE", clean(ext)[:3]
    candidate, n = base[:8], 0
    while (candidate, ext) in used:
        n += 1
        tag = f"~{n}"
        candidate = base[:8 - len(tag)] + tag
    used.add((candidate, ext))
    return candidate.ljust(8).encode() + ext.ljust(3).encode()


def main(image, pairs, partition=0):
    fat = Fat(image, partition)
    used_by_dir = {}

    def resolve(path):
        parent = 0
        for part in [p for p in re.split(r"[\\/]", path) if p]:
            used = used_by_dir.setdefault(parent, set())
            parent = fat.mkdir(parent, part.upper().ljust(11).encode()[:11] if len(part) <= 8 else short_name(part, used, True))
        return parent

    def copy_dir(parent, src_dir):
        nonlocal total
        used = used_by_dir.setdefault(parent, set())
        for name in sorted(os.listdir(src_dir)):
            full = os.path.join(src_dir, name)
            if os.path.isdir(full):
                short = short_name(name, used, directory=True)
                sub = fat.mkdir(parent, short)
                copy_dir(sub, full)
            elif os.path.isfile(full):
                short = short_name(name, used)
                fat.put_file(parent, short, open(full, "rb").read())
                total += 1

    total = 0
    for pair in pairs:
        target, _, source = pair.partition("=")
        if os.path.isfile(source):
            folder, _, name = target.replace("\\", "/").rpartition("/")
            parent = resolve(folder)
            used = used_by_dir.setdefault(parent, set())
            base, _, ext = name.upper().partition(".")
            short = base[:8].ljust(8).encode() + ext[:3].ljust(3).encode()
            used.add((base[:8], ext[:3]))
            fat.put_file(parent, short, open(source, "rb").read())
            total += 1
            print(f"{target.upper()} <- {source}")
            continue
        parent = resolve(target)
        copy_dir(parent, source)
    fat.save()
    print(f"Skopiowano {total} plikow do {image} (partycja {fat.partition})")


def parse_args(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("image", help="obraz dysku z tablica MBR")
    parser.add_argument("--partition", type=int, default=0, metavar="N", help="wpis MBR 1-4; 0 = pierwsza partycja FAT (domyslnie)")
    parser.add_argument("-r", "--recursive", action="store_true", help="kopiuj podkatalogi rekurencyjnie (domyslnie wlaczone dla katalogow)")
    parser.add_argument("mappings", nargs="+", metavar="CEL=ZRODLO", help="plik albo katalog hosta i jego cel na obrazie")
    args = parser.parse_intermixed_args(argv)
    if not 0 <= args.partition <= 4:
        parser.error("--partition musi byc 0 (pierwsza partycja FAT) albo 1-4")
    for pair in args.mappings:
        target, sep, source = pair.partition("=")
        if not sep or not target:
            parser.error(f"'{pair}' nie ma postaci CEL=ZRODLO")
        if not os.path.exists(source):
            parser.error(f"nie ma pliku ani katalogu ZRODLO: {source}")
    return args


if __name__ == "__main__":
    arguments = parse_args(sys.argv[1:])
    main(arguments.image, arguments.mappings, arguments.partition)
