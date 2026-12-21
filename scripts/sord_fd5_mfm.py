"""Strict HxC HXCMFM track decoding and Sord FD-5 sector export."""

import binascii
import struct

HEADER = struct.Struct("<7sHBHHBI")
TRACK = struct.Struct("<HBII")
SYNC = bytes.fromhex("448944894489")
CRC_PREFIX = b"\xa1\xa1\xa1"


def crc_ok(field):
    return binascii.crc_hqx(CRC_PREFIX + field[:-2], 0xffff) == int.from_bytes(field[-2:], "big")


def sync_positions(track):
    """Find three missing-clock A1 marks at any bit alignment, including the index."""
    for shift in range(8):
        if shift:
            aligned = bytes(((a << shift) & 255) | (b >> (8 - shift))
                            for a, b in zip(track, track[1:] + track[:1]))
        else:
            aligned = track
        scan = aligned + aligned[:len(SYNC) - 1]
        start = 0
        while (at := scan.find(SYNC, start)) >= 0 and at < len(track):
            position = at * 8 + shift
            if position < len(track) * 8:
                yield position
            start = at + 1


def read_field(track, position, count):
    """Decode ordinary MFM words following the three missing-clock A1 words."""
    if count * 16 + 48 > len(track) * 8:
        raise ValueError("Field exceeds track length")
    previous = 1  # A1 ends in a data bit of 1.
    result = bytearray()
    position += 48
    for _ in range(count):
        word = 0
        for _ in range(2):
            index, shift = divmod(position % (len(track) * 8), 8)
            word = (word << 8) | (((track[index] << shift) & 255) |
                                   (track[(index + 1) % len(track)] >> (8 - shift)))
            position += 8
        value = 0
        for bit in range(7, -1, -1):
            clock = (word >> (bit * 2 + 1)) & 1
            data = (word >> (bit * 2)) & 1
            if clock != int(not (previous or data)):
                raise ValueError("Invalid MFM clock bit")
            value = (value << 1) | data
            previous = data
        result.append(value)
    return bytes(result)


def decode_track(track, cylinder, side, file_offset):
    marks = []
    for position in sorted(sync_positions(track)):
        mark = read_field(track, position, 1)[0]
        if mark not in (0xfe, 0xfb, 0xf8):
            raise ValueError(f"Unsupported address mark {mark:02X}")
        marks.append((position, mark))
    first = next((i for i, (_, mark) in enumerate(marks) if mark == 0xfe), None)
    if first is None:
        raise ValueError(f"No ID address mark on track {cylinder}/{side}")
    marks = marks[first:] + marks[:first]
    pending = None
    records = []
    for position, mark in marks:
        if mark == 0xfe:
            if pending is not None:
                raise ValueError("ID without a data address mark")
            field = read_field(track, position, 7)
            _, c, h, r, n = field[:5]
            if n > 7:
                raise ValueError("Unsupported sector size code")
            pending = (position, c, h, r, n, crc_ok(field))
        else:
            if pending is None:
                raise ValueError("Data address mark without an ID")
            id_pos, c, h, r, n, id_crc = pending
            field = read_field(track, position, 1 + (128 << n) + 2)
            data_crc = crc_ok(field)
            records.append({
                "c": c, "h": h, "r": r, "n": n, "data_hex": field[1:-2].hex(),
                "crc_ok": id_crc and data_crc, "id_crc_ok": id_crc, "data_crc_ok": data_crc,
                "deleted": mark == 0xf8, "track": cylinder, "side": side,
                "source_offset": file_offset + id_pos // 8, "source_bit": id_pos % 8,
            })
            pending = None
    if pending is not None:
        raise ValueError("ID without a data address mark")
    return records


def decode_hxc(image):
    """Read the packed HxC HXCMFM container; never infer sector CRCs from payload alone."""
    if len(image) < HEADER.size:
        raise ValueError("Truncated HxC header")
    magic, cylinders, sides, _, bitrate, _, table = HEADER.unpack_from(image)
    if magic != b"HXCMFM\0" or not 1 <= cylinders <= 256 or sides not in (1, 2) or not bitrate:
        raise ValueError("Invalid HxC header")
    table_end = table + cylinders * sides * TRACK.size
    if table < HEADER.size or table_end > len(image):
        raise ValueError("Invalid HxC track table")
    tracks = {}
    ranges = [(0, HEADER.size), (table, table_end)]
    for i in range(cylinders * sides):
        c, h, length, offset = TRACK.unpack_from(image, table + i * TRACK.size)
        if c >= cylinders or h >= sides or (c, h) in tracks or not length or offset + length > len(image):
            raise ValueError("Invalid or duplicate HxC track")
        tracks[c, h] = (offset, length)
        ranges.append((offset, offset + length))
    ranges.sort()
    if any(left[1] > right[0] for left, right in zip(ranges, ranges[1:])):
        raise ValueError("Overlapping HxC regions")
    records = []
    for (c, h), (offset, length) in sorted(tracks.items()):
        records.extend(decode_track(image[offset:offset + length], c, h, offset))
    return records


def export_fd5(records, heads):
    if type(heads) is not int or heads not in (1, 2):
        raise ValueError("heads must be 1 or 2")
    expected = {(c, h, r) for c in range(40) for h in range(heads) for r in range(1, 17)}
    sectors = {}
    for record in records:
        try:
            if any(type(record[key]) is not int for key in ("c", "h", "r", "n", "track", "side")):
                raise ValueError("Non-integer sector address")
            key = (record["c"], record["h"], record["r"])
            data = bytes.fromhex(record["data_hex"])
            valid = (key in expected and key not in sectors and record["n"] == 1
                     and record["track"] == key[0] and record["side"] == key[1]
                     and len(data) == 256 and record.get("crc_ok") is True
                     and record.get("id_crc_ok") is True and record.get("data_crc_ok") is True
                     and record.get("deleted") is False)
        except (KeyError, TypeError, ValueError) as error:
            raise ValueError("Malformed sector record") from error
        if not valid:
            raise ValueError(f"Invalid or duplicate sector {key}")
        sectors[key] = data
    missing = expected - sectors.keys()
    if missing:
        raise ValueError(f"Missing sector IDs: {sorted(missing)}")
    return b"".join(sectors[key] for key in sorted(expected))
