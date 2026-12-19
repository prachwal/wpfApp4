"""Compare C128 VDC write-sweep outputs captured as hexadecimal groups."""
import argparse
from pathlib import Path
import re
import sys


def parse(text):
    groups = [token for token in text.split() if re.fullmatch(r"[0-9a-fA-F]{8}", token)]
    if len(groups) != 17:
        raise ValueError("Expected 17 groups of eight hexadecimal digits.")
    records = [bytes.fromhex(group) for group in groups]
    for index, record in enumerate(records):
        if record[0] != index:
            raise ValueError(f"Invalid write-sweep record {index}.")
    return records


def differences(reference, observed):
    for expected, actual in zip(reference, observed):
        for field, a, b in (("ready", expected[1] & 0x80, actual[1] & 0x80),
                            ("vblank", expected[1] & 0x20, actual[1] & 0x20),
                            ("address low", expected[2], actual[2]),
                            ("data", expected[3], actual[3])):
            if a != b:
                yield f"Sample {expected[0]} {field}: reference {a:02X}, observed {b:02X}"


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
    print("\n".join(changes) if changes else "No differences in ready, vblank, address or data.")
    return int(bool(changes))


if __name__ == "__main__":
    sys.exit(main())
