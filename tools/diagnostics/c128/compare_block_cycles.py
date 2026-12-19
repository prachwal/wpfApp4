"""Compare C128 VDC block-cycle probe outputs."""
import argparse
from pathlib import Path
import re
import sys

LENGTHS = (1, 4, 7, 8, 9, 15, 16, 17, 23, 24, 25, 31, 32, 64, 128, 256)


def parse(text):
    tokens = [token for token in text.split() if re.fullmatch(r"[0-9a-fA-F]{2}", token)]
    if len(tokens) != 64:
        raise ValueError("Expected 64 two-digit hexadecimal values.")
    values = [int(token, 16) for token in tokens]
    if any(value > 161 for value in values):
        raise ValueError("Invalid sled sample.")
    # A1 denotes a timeout; the other series can still provide a measurement.
    return [min(([2 * a] if a < 161 else []) + ([2 * b + 3] if b < 161 else []), default=None)
            for a, b in zip(values[:32], values[32:])]


def differences(reference, observed):
    for index, (expected, actual) in enumerate(zip(reference, observed)):
        if expected != actual:
            operation = "fill" if index < 16 else "copy"
            yield f"{operation} {LENGTHS[index % 16]} bytes: reference {expected}, observed {actual}"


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
    if changes:
        print("\n".join(changes))
    if None in reference or None in observed:
        print("Incomplete measurement: both sleds timed out for at least one operation.", file=sys.stderr)
        return 2
    if not changes:
        print("No differences in measured delays.")
    return int(bool(changes))


if __name__ == "__main__":
    sys.exit(main())
