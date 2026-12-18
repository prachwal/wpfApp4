"""Compare aligned grayscale PGM scans of a Silentype calibration page."""
import argparse
import math
from pathlib import Path


def read_pgm(path):
    data = path.read_bytes()
    position = 0

    def token():
        nonlocal position
        while position < len(data):
            if data[position] in b" \t\r\n":
                position += 1
            elif data[position] == 35:
                end = data.find(b"\n", position)
                position = len(data) if end < 0 else end + 1
            else:
                break
        start = position
        while position < len(data) and data[position] not in b" \t\r\n#":
            position += 1
        if start == position:
            raise ValueError("Incomplete PGM header")
        return data[start:position]

    magic = token()
    width, height, maximum = int(token()), int(token()), int(token())
    if magic not in (b"P2", b"P5") or width <= 0 or height <= 0 or not 1 <= maximum <= 255:
        raise ValueError("Expected 8-bit P2 or P5 grayscale PGM")
    if magic == b"P5":
        if data[position:position + 2] == b"\r\n":
            position += 2
        elif position < len(data) and data[position] in b" \t\r\n":
            position += 1
        else:
            raise ValueError("Missing PGM raster separator")
        values = data[position:]
    else:
        values = [int(token()) for _ in range(width * height)]
    if len(values) != width * height or any(value > maximum or value < 0 for value in values):
        raise ValueError("Invalid PGM raster")
    return width, height, [1 - value / maximum for value in values]


def compare(reference, measured, radius=4):
    width, height, expected = read_pgm(reference)
    w, h, observed = read_pgm(measured)
    if (w, h) != (width, height) or min(width, height) <= 2 * radius:
        raise ValueError("Images must have identical dimensions larger than the alignment window")
    fits = []
    for dy in range(-radius, radius + 1):
        for dx in range(-radius, radius + 1):
            count = sx = sy = sxx = sxy = syy = 0
            for y in range(radius, height - radius):
                for x in range(radius, width - radius):
                    a = expected[y * width + x]
                    b = observed[(y + dy) * width + x + dx]
                    count += 1
                    sx += a
                    sy += b
                    sxx += a * a
                    sxy += a * b
                    syy += b * b
            variance = sxx - sx * sx / count
            if variance <= 0:
                raise ValueError("Reference has no density variation")
            covariance = sxy - sx * sy / count
            gain = covariance / variance
            offset = (sy - gain * sx) / count
            error = max(0, (syy - sy * sy / count - gain * covariance) / count)
            fits.append((error, dx, dy, gain, offset))
    error, dx, dy, gain, offset = min(fits)
    return dx, dy, gain, offset, math.sqrt(error)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("measured", type=Path)
    args = parser.parse_args()
    dx, dy, gain, offset, rms = compare(args.reference, args.measured)
    print(f"Offset pixels: {dx}, {dy}; density gain: {gain:.6g}; offset: {offset:.6g}; RMS: {rms:.6g}")
