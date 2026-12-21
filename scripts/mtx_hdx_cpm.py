"""Read the documented Memotech CP/M diskdefs from strict ImageDisk images."""

import math
import struct

# cpmtools 2.21 diskdefs: seclen=128, sectrk=26, skew=1, boottrk=2.
DISKDEFS = {
    "memotech-type03": {"cylinders": 40, "sides": 2, "tracks": 98, "maxdir": 64},
    "memotech-type07": {"cylinders": 80, "sides": 2, "tracks": 196, "maxdir": 128},
}
SECTOR = 256
RECORD = 128
LOGICAL_TRACK = 26 * RECORD
BLOCK = 2048
BOOT = 2 * LOGICAL_TRACK


def imd_raw(data, diskdef):
    """Return physical sectors in cylinder, side, sector order, rejecting damaged sectors."""
    geometry = DISKDEFS[diskdef]
    end = data.find(b"\x1a")
    if not data.startswith(b"IMD ") or end < 0:
        raise ValueError("Invalid ImageDisk header")
    pos, sectors = end + 1, {}

    def take(count):
        nonlocal pos
        if pos + count > len(data):
            raise ValueError("Truncated ImageDisk")
        result = data[pos:pos+count]
        pos += count
        return result

    tracks = set()
    while pos < len(data):
        mode, cylinder, flags, count, size_code = take(5)
        side = flags & 0x3f
        if (mode > 5 or cylinder >= geometry["cylinders"] or side >= geometry["sides"]
                or count != 16 or size_code != 1 or (cylinder, side) in tracks):
            raise ValueError("Unexpected or duplicate ImageDisk track")
        tracks.add((cylinder, side))
        ids = take(count)
        cylinders = take(count) if flags & 0x80 else bytes([cylinder]) * count
        sides = take(count) if flags & 0x40 else bytes([side]) * count
        if set(ids) != set(range(1, 17)) or any(c != cylinder for c in cylinders) or any(h != side for h in sides):
            raise ValueError("Unexpected ImageDisk sector IDs")
        for i, sector in enumerate(ids):
            kind = take(1)[0]
            if kind == 1:
                payload = take(SECTOR)
            elif kind == 2:
                payload = take(1) * SECTOR
            else:
                raise ValueError("Missing, deleted or error-marked ImageDisk sector")
            sectors[cylinder, side, sector] = payload
    expected = {(c, h, r) for c in range(geometry["cylinders"])
                for h in range(geometry["sides"]) for r in range(1, 17)}
    if sectors.keys() != expected:
        raise ValueError("Incomplete ImageDisk geometry")
    return b"".join(sectors[key] for key in sorted(expected))


def cpm_files(raw, diskdef):
    """Extract 128-byte-record files using the named logical diskdef."""
    geometry = DISKDEFS[diskdef]
    capacity = geometry["tracks"] * LOGICAL_TRACK
    if len(raw) != geometry["cylinders"] * geometry["sides"] * 16 * SECTOR or len(raw) < capacity:
        raise ValueError("Image size does not match diskdef")
    directory = raw[BOOT:BOOT + geometry["maxdir"] * 32]
    allocation_blocks = (capacity - BOOT) // BLOCK
    wide = allocation_blocks > 256
    exm = 0 if wide else 1
    reserved = math.ceil(len(directory) / BLOCK)
    files, allocated = {}, set()
    for pos in range(0, len(directory), 32):
        entry = directory[pos:pos+32]
        user = entry[0]
        if user == 0xe5:
            continue
        if user > 15:
            raise ValueError("Unsupported CP/M directory entry")
        name = bytes(c & 0x7f for c in entry[1:12]).decode("ascii")
        stem, suffix = name[:8].rstrip(), name[8:].rstrip()
        if not stem or any(c not in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789!#$%&'()-@^_{}~" for c in stem + suffix):
            raise ValueError("Unsafe or invalid CP/M filename")
        extent = (entry[14] & 0x3f) * 32 + (entry[12] & 0x1f)
        records = entry[15]
        if records > 128:
            raise ValueError("Invalid CP/M record count")
        length = ((extent & exm) * 128 + records) * RECORD
        slots = struct.unpack("<8H", entry[16:32]) if wide else entry[16:32]
        needed = math.ceil(length / BLOCK)
        if needed > len(slots):
            raise ValueError("Extent exceeds allocation slots")
        blocks = []
        for block in slots[:needed]:
            if block < reserved or block >= allocation_blocks or block in allocated:
                raise ValueError("Invalid or duplicate CP/M allocation block")
            allocated.add(block)
            start = BOOT + block * BLOCK
            blocks.append(raw[start:start+BLOCK])
        key = (user, stem, suffix)
        group = extent & ~exm
        extents = files.setdefault(key, {})
        if group in extents:
            raise ValueError("Duplicate CP/M extent")
        extents[group] = b"".join(blocks)[:length]
    result = {}
    for (user, stem, suffix), extents in files.items():
        expected = list(range(0, len(extents) * (exm + 1), exm + 1))
        if sorted(extents) != expected:
            raise ValueError("Missing CP/M extent")
        filename = f"u{user:02d}-{stem}" + (f".{suffix}" if suffix else "")
        result[filename] = b"".join(extents[i] for i in expected)
    return raw[:BOOT], result
