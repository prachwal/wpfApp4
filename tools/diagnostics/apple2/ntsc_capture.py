"""Generate an Applesoft HGR test pattern and compare sampled active video."""
import argparse
import csv
import math
from pathlib import Path
from statistics import median

LINES = 192
SAMPLES = 560
LINE_SECONDS = 910 / 14_318_180


def analyze_sync(samples, threshold):
    """Measure sync pulses in a continuous, time-stamped composite capture."""
    pulses = []
    start = previous_time = previous_level = None
    for time, level in samples:
        if not (math.isfinite(time) and math.isfinite(level)):
            raise ValueError("Non-finite sync sample")
        if previous_time is not None:
            if time <= previous_time:
                raise ValueError("Sample times must increase")
            falling = previous_level >= threshold > level
            rising = previous_level < threshold <= level
            if falling or rising:
                edge = previous_time + (time - previous_time) * (threshold - previous_level) / (level - previous_level)
                if falling:
                    start = edge
                elif start is not None:
                    pulses.append((start, edge - start))
                    start = None
        previous_time, previous_level = time, level
    horizontal = [start for start, width in pulses if 2e-6 <= width <= 8e-6]
    widths = [width for _, width in pulses if 2e-6 <= width <= 8e-6]
    periods = [b - a for a, b in zip(horizontal, horizontal[1:]) if 50e-6 <= b - a <= 75e-6]
    if not periods:
        raise ValueError("No consecutive horizontal sync pulses found")
    period = median(periods)
    vertical = [start for start, width in pulses if width > 12e-6]
    groups = []
    for pulse in vertical:
        if not groups or pulse - groups[-1][-1] > 2 * period:
            groups.append([])
        groups[-1].append(pulse)
    frames = [b[0] - a[0] for a, b in zip(groups, groups[1:])]
    return {
        "horizontal_pulses": len(horizontal),
        "line_seconds": period,
        "sync_seconds": median(widths),
        "vertical_groups": len(groups),
        "frame_lines": [round(frame / period) for frame in frames],
    }


def sync_capture(path, threshold):
    with path.open(newline="", encoding="ascii") as capture:
        rows = csv.DictReader(capture)
        result = analyze_sync(((float(row["time"]), float(row["level"])) for row in rows), threshold)
    print(f"Horizontal pulses: {result['horizontal_pulses']}; line: {result['line_seconds'] * 1e6:.4f} us; "
          f"sync: {result['sync_seconds'] * 1e6:.4f} us")
    print(f"Line error: {(result['line_seconds'] - LINE_SECONDS) * 1e9:.2f} ns; "
          f"vertical groups: {result['vertical_groups']}; lines/frame: {result['frame_lines']}")


def pattern():
    bands = []
    for band in range(8):
        row = []
        for column in range(40):
            values = (
                0x00, 0x7F, 0x55, 0x2A, 0xD5, 0xAA,
                0x55 if column < 20 else 0x2A,
                0x40 if column % 2 == 0 else 0x81,
            )
            row.append(values[band])
        bands.append(row)
    return bands


def waveform(row):
    samples = [0] * SAMPLES
    for column, value in enumerate(row):
        delay = value >> 7
        for bit in range(7):
            if value & (1 << bit):
                position = (column * 7 + bit) * 2 + delay
                samples[position] = 1
                if position + 1 < SAMPLES:
                    samples[position + 1] = 1
    return samples


def chroma(row):
    padded = [0, 0] + waveform(row) + [0, 0]
    i, q = [], []
    for x in range(SAMPLES // 2):
        a, b, c, d = padded[2 * x + 1:2 * x + 5]
        i.append(b + c - a - d if x % 2 == 0 else a + d - b - c)
        q.append(c + d - a - b if x % 2 == 0 else a + b - c - d)
    return i, q


def filter_chroma(values, order):
    weights = [math.comb(order, k) for k in range(order + 1)]
    radius = (order + 1) // 2
    scale = 2 ** order
    return [sum(values[x + k - radius] * weight for k, weight in enumerate(weights)
                if 0 <= x + k - radius < len(values)) / scale for x in range(len(values))]


def fit_receiver(path):
    measured = [[None] * (SAMPLES // 2) for _ in range(LINES)]
    with path.open(newline="", encoding="ascii") as capture:
        for row in csv.DictReader(capture):
            line, pixel = int(row["line"]), int(row["pixel"])
            values = float(row["i"]), float(row["q"])
            if not (0 <= line < LINES and 0 <= pixel < SAMPLES // 2 and all(map(math.isfinite, values))):
                raise ValueError("Invalid receiver sample")
            if measured[line][pixel] is not None:
                raise ValueError("Duplicate receiver sample")
            measured[line][pixel] = values
    if any(value is None for line in measured for value in line):
        raise ValueError("Receiver capture must contain all 192 lines and 280 pixels per line")
    raw = [chroma(row) for row in pattern()]
    fits = []
    for order in range(2, 21):
        filtered = [[filter_chroma(axis, order) for axis in band] for band in raw]
        error = 0
        for axis in range(2):
            count = sx = sy = sxx = sxy = syy = 0
            for line, samples in enumerate(measured):
                for x in range(6, SAMPLES // 2 - 6):
                    a, b = filtered[line // 24][axis][x], samples[x][axis]
                    count += 1
                    sx += a
                    sy += b
                    sxx += a * a
                    sxy += a * b
                    syy += b * b
            variance = sxx - sx * sx / count
            covariance = sxy - sx * sy / count
            error += max(0, syy - sy * sy / count - covariance * covariance / variance) / count
        fits.append((error, order))
    error, order = min(fits)
    cutoff = math.acos(2 ** (-0.5 / order)) * (14_318_180 / 2) / math.pi
    print(f"Best binomial order: {order}; -3 dB: {cutoff:.1f} Hz; combined RMS: {math.sqrt(error):.6g}")


def basic_listing(bands):
    lines = [
        "10 HGR",
        "20 POKE 49234,0",
        "30 DIM P(7,39)",
        "40 FOR B=0 TO 7:FOR X=0 TO 39:READ P(B,X):NEXT X:NEXT B",
        "50 FOR Y=0 TO 191",
        "60 A=8192+(Y-8*INT(Y/8))*1024",
        "70 A=A+(INT(Y/8)-8*INT(Y/64))*128+INT(Y/64)*40",
        "80 B=INT(Y/24):FOR X=0 TO 39:POKE A+X,P(B,X):NEXT X",
        "90 NEXT Y",
        "100 END",
    ]
    number = 110
    for row in bands:
        for start in range(0, 40, 10):
            lines.append(f"{number} DATA " + ",".join(map(str, row[start:start + 10])))
            number += 10
    return "\n".join(lines) + "\n"


def generate(directory):
    directory.mkdir(parents=True, exist_ok=True)
    bands = pattern()
    (directory / "NTSC-PATTERN.bas").write_text(basic_listing(bands), encoding="ascii")
    with (directory / "expected.csv").open("w", newline="", encoding="ascii") as output:
        writer = csv.writer(output)
        writer.writerow(("line", "sample", "level"))
        for line in range(LINES):
            for sample, level in enumerate(waveform(bands[line // 24])):
                writer.writerow((line, sample, level))


def compare(path):
    measured = [[None] * SAMPLES for _ in range(LINES)]
    with path.open(newline="", encoding="ascii") as capture:
        for row in csv.DictReader(capture):
            line, sample, level = int(row["line"]), int(row["sample"]), float(row["level"])
            if not (0 <= line < LINES and 0 <= sample < SAMPLES and math.isfinite(level)):
                raise ValueError("Invalid sample coordinates or voltage")
            if measured[line][sample] is not None:
                raise ValueError("Duplicate sample")
            measured[line][sample] = level
    if any(value is None for line in measured for value in line):
        raise ValueError("Capture must contain all 192 active lines and 560 samples per line")
    expected = [waveform(row) for row in pattern()]
    fits = []
    for lag in range(-4, 5):
        count = sx = sy = sxx = sxy = syy = 0
        for line, samples in enumerate(measured):
            reference = expected[line // 24]
            for x in range(4, SAMPLES - 4):
                a, b = reference[x], samples[x + lag]
                count += 1
                sx += a
                sy += b
                sxx += a * a
                sxy += a * b
                syy += b * b
        variance = sxx - sx * sx / count
        gain = (sxy - sx * sy / count) / variance
        offset = (sy - gain * sx) / count
        error = max(0, (syy - sy * sy / count - gain * (sxy - sx * sy / count)) / count)
        fits.append((error, lag, gain, offset))
    error, lag, gain, offset = min(fits)
    print(f"Best sample lag: {lag}; gain: {gain:.6g}; offset: {offset:.6g}; RMS: {math.sqrt(error):.6g}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("generate").add_argument("directory", type=Path)
    commands.add_parser("compare").add_argument("capture", type=Path)
    commands.add_parser("fit-receiver").add_argument("capture", type=Path)
    sync = commands.add_parser("sync")
    sync.add_argument("capture", type=Path)
    sync.add_argument("--threshold", type=float, required=True, help="Sync threshold in capture voltage units")
    args = parser.parse_args()
    if args.command == "generate":
        generate(args.directory)
    elif args.command == "compare":
        compare(args.capture)
    elif args.command == "fit-receiver":
        fit_receiver(args.capture)
    else:
        sync_capture(args.capture, args.threshold)


if __name__ == "__main__":
    main()
