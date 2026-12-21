"""Candidate ESC K graphics interpretation for Sord BASIC-F streams."""

import struct
import zlib


def parse(data):
    """Return lossless tokens; unknown bytes remain individual opaque tokens."""
    tokens = []
    pos = 0
    while pos < len(data):
        start = pos
        if data[pos:pos + 2] == b"\x1bK":
            if pos + 4 > len(data):
                raise ValueError(f"Truncated ESC K header at {pos}")
            count = int.from_bytes(data[pos + 2:pos + 4], "little")
            pos += 4 + count
            if pos > len(data):
                raise ValueError(f"Truncated ESC K payload at {start}")
            tokens.append({"type": "graphics_candidate", "offset": start,
                           "raw": data[start:pos].hex(), "columns": data[start + 4:pos].hex()})
        else:
            pos += 1
            kind = {13: "cr", 10: "lf"}.get(data[start], "unclassified")
            tokens.append({"type": kind, "offset": start, "raw": data[start:pos].hex()})
    return tokens


def pixels(tokens, msb_top=True):
    """Render graphics only. CR/LF follow the current C# preview's cursor spacing."""
    x = y = width = height = 0
    ink = set()
    for token in tokens:
        if token["type"] == "cr":
            x = 0
        elif token["type"] == "lf":
            y += 12
        elif token["type"] == "graphics_candidate":
            columns = bytes.fromhex(token["columns"])
            if columns and max(width, x + len(columns)) * max(height, y + 8) > 16_000_000:
                raise ValueError("Preview exceeds 16 million pixels")
            for column in columns:
                for row in range(8):
                    if column & (1 << (7 - row if msb_top else row)):
                        ink.add((x, y + row))
                x += 1
            width = max(width, x)
            height = max(height, y + 8 if columns else 0)
    width, height = max(1, width), max(1, height)
    if width * height > 16_000_000:
        raise ValueError("Preview exceeds 16 million pixels")
    return width, height, ink


def png(width, height, ink):
    """Deterministic 8-bit grayscale PNG, one pixel per candidate dot."""
    def chunk(name, data):
        return struct.pack(">I", len(data)) + name + data + struct.pack(">I", zlib.crc32(name + data))

    rows = bytearray()
    for y in range(height):
        rows.append(0)
        rows.extend(0 if (x, y) in ink else 255 for x in range(width))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 0, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b""))
