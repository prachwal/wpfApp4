"""Compare V9938 CPU VRAM sweep CSV files from hardware and the emulator."""

import argparse
import csv
from pathlib import Path

FIELDS = ("screen", "r8_mask", "nops", "phase", "first", "second")


def read_sweep(path):
    results = {}
    with path.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        if tuple(reader.fieldnames or ()) != FIELDS:
            raise ValueError(f"{path}: invalid header")
        for row in reader:
            key = tuple(int(row[field]) for field in FIELDS[:4])
            if key[0] not in range(5, 9) or key[1] not in (0, 2) or key[2] not in range(9) or key[3] not in range(8):
                raise ValueError(f"{path}: invalid sample {key}")
            data = tuple(int(row[field], 16) for field in FIELDS[4:])
            if key in results or any(not 0 <= value <= 255 for value in data):
                raise ValueError(f"{path}: duplicate or invalid sample {key}")
            results[key] = data
    if len(results) != 4 * 2 * 9 * 8:
        raise ValueError(f"{path}: expected 576 samples, found {len(results)}")
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("hardware", type=Path)
    parser.add_argument("emulator", type=Path)
    args = parser.parse_args()
    try:
        hardware, emulator = read_sweep(args.hardware), read_sweep(args.emulator)
    except (OSError, ValueError, TypeError) as error:
        parser.error(str(error))
    differences = 0
    for screen in range(5, 9):
        for mask in (0, 2):
            mismatches = [(key, hardware[key], emulator[key]) for key in hardware
                          if key[:2] == (screen, mask) and hardware[key] != emulator[key]]
            differences += len(mismatches)
            print(f"SCREEN {screen}, R8 mask {mask}: {len(mismatches)}/72 differing samples")
            for key, expected, actual in mismatches[:8]:
                print(f"  nops={key[2]} phase={key[3]}: hardware {expected}, emulator {actual}")
    return int(differences != 0)


if __name__ == "__main__":
    raise SystemExit(main())
