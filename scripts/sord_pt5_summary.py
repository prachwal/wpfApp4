"""Summarize candidate ESC K blocks without assigning meaning to unknown bytes."""

from collections import Counter

from sord_pt5 import parse


def summarize(data):
    tokens = parse(data)
    blocks = [bytes.fromhex(t["columns"]) for t in tokens if t["type"] == "graphics_candidate"]
    return {
        "bytes": len(data),
        "block_lengths": dict(sorted(Counter(map(len, blocks)).items())),
        "controls": dict(sorted(Counter(t["type"] for t in tokens if t["type"] in ("cr", "lf")).items())),
        "unclassified_bytes": sum(t["type"] == "unclassified" for t in tokens),
        "first_block": blocks[0].hex() if blocks else None,
        "last_block": blocks[-1].hex() if blocks else None,
    }


def check_listing(source, prt, pri):
    """Check the observed LIST representation for these controlled ASCII sources."""
    tokens = parse(pri)
    blocks = [t for t in tokens if t["type"] == "graphics_candidate"]
    if prt.lower() != source.lower().encode("ascii") + b"\r\n":
        raise ValueError("PRT differs from source listing")
    if (len(blocks) != len(source) or any(len(bytes.fromhex(t["columns"])) != 8 for t in blocks)
            or pri[-2:] != b"\r\n" or len(tokens) != len(blocks) + 2):
        raise ValueError("PRI differs from the observed 8-column LIST format")


def check_output(count, code, prt, pri):
    """Validate the observed PRINT# output, including firmware-inserted line breaks."""
    expected = {13: b"\r\n", 10: b"\n", 12: b"\x0c"}.get(code, bytes([code]) * count)
    if prt != expected and not (count > 9 and prt.replace(b"\r\n", b"") == expected):
        raise ValueError("Unexpected PRT output")
    tokens = parse(pri)
    blocks = [t for t in tokens if t["type"] == "graphics_candidate"]
    if code == 13:
        if pri != b"\r\n":
            raise ValueError("Unexpected PRI CR output")
    elif (len(blocks) != count or any(len(bytes.fromhex(t["columns"])) != 8 for t in blocks)
          or any(t["type"] == "unclassified" for t in tokens)):
        raise ValueError("Unexpected PRI character blocks")
    elif any(t["columns"] != blocks[0]["columns"] for t in blocks):
        raise ValueError("Repeated PRI characters have different glyphs")
