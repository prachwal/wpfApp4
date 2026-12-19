"""Compare two C128 VDC access probe outputs."""
import argparse
from pathlib import Path
import re
import sys


def parse(text):
    groups = [token for token in text.split() if re.fullmatch(r"[0-9a-fA-F]{8}", token)]
    if len(groups) != 8:
        raise ValueError("Expected eight groups of eight hexadecimal digits.")
    return [bytes.fromhex(group) for group in groups]


def differences(reference, observed):
    for i, (expected, actual) in enumerate(zip(reference, observed)):
        operation = f"{'write' if i < 4 else 'read'} {i % 4 + 1}"
        fields = (
            ("data", expected[0], actual[0]),
            ("ready", expected[1] & 0x80, actual[1] & 0x80),
            ("vblank", expected[1] & 0x20, actual[1] & 0x20),
            ("address", int.from_bytes(expected[2:], "big"), int.from_bytes(actual[2:], "big")),
        )
        for field, a, b in fields:
            if a != b:
                yield f"{operation} {field}: reference {a:X}, observed {b:X}"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("observed", type=Path)
    args = parser.parse_args()
    try:
        reference = parse(args.reference.read_text(encoding="utf-8-sig"))
        observed = parse(args.observed.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as error:
        print(error, file=sys.stderr)
        return 2
    changes = list(differences(reference, observed))
    print("\n".join(changes) if changes else "No differences in data, ready, vblank or address.")
    return int(bool(changes))


if __name__ == "__main__":
    sys.exit(main())
