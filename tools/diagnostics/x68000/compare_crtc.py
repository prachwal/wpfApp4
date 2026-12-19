"""Compare cycle-aligned CRTC GPIP traces from the emulator and hardware."""
import argparse
import csv
from pathlib import Path

PINS = ("gpip4", "gpip6", "gpip7")


def load_trace(path):
    with Path(path).open(newline="", encoding="utf-8-sig") as stream:
        reader = csv.DictReader(stream)
        if reader.fieldnames != ["cycle", *PINS]:
            raise ValueError(f"{path}: expected cycle,gpip4,gpip6,gpip7")
        rows = []
        for row in reader:
            cycle = int(row["cycle"])
            levels = tuple(int(row[pin]) for pin in PINS)
            if cycle < 0 or (rows and cycle <= rows[-1][0]) or any(v not in (0, 1) for v in levels):
                raise ValueError(f"{path}: invalid cycle or pin level")
            rows.append((cycle, levels))
    if len(rows) < 2 or rows[0][0] != 0:
        raise ValueError(f"{path}: trace must start at cycle 0 and include an end sample")
    return rows


def compare(emulator, hardware, tolerance):
    problems = []
    if abs(emulator[-1][0] - hardware[-1][0]) > tolerance:
        problems.append(f"duration: {emulator[-1][0]} vs {hardware[-1][0]} cycles")
    for index, pin in enumerate(PINS):
        def edges(rows):
            return [(cycle, levels[index]) for (_, before), (cycle, levels) in zip(rows, rows[1:])
                    if before[index] != levels[index]]

        if emulator[0][1][index] != hardware[0][1][index]:
            problems.append(f"{pin}: initial level differs")
        expected, actual = edges(emulator), edges(hardware)
        if len(expected) != len(actual):
            problems.append(f"{pin}: {len(expected)} vs {len(actual)} edges")
        for number, ((ec, ev), (hc, hv)) in enumerate(zip(expected, actual)):
            if ev != hv or abs(ec - hc) > tolerance:
                problems.append(f"{pin} edge {number}: {ec}:{ev} vs {hc}:{hv}")
                break
    return problems


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("emulator", type=Path)
    parser.add_argument("hardware", type=Path)
    parser.add_argument("--tolerance", type=int, default=0, help="allowed difference in CPU cycles")
    args = parser.parse_args()
    if args.tolerance < 0:
        parser.error("tolerance must be nonnegative")
    try:
        problems = compare(load_trace(args.emulator), load_trace(args.hardware), args.tolerance)
    except (ValueError, KeyError, TypeError, OSError) as error:
        parser.error(str(error))
    print("\n".join(problems) if problems else "CRTC pin traces match")
    return int(bool(problems))


if __name__ == "__main__":
    raise SystemExit(main())
