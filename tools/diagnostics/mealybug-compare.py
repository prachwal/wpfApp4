"""Compare local Mealybug ROMs with their reference PNGs. Requires Pillow and .NET 10."""
import argparse
import fnmatch
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT / "tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests/WpfApp4.Emu.Machines.GameBoy.Tests.csproj"
# Normalize the CGB background and object boot palettes to the DMG gray shades.
CGB_SHADES = {(123, 255, 49): (173, 173, 173), (0, 99, 198): (82, 82, 82),
              (255, 132, 132): (173, 173, 173), (148, 57, 57): (82, 82, 82),
              (255, 255, 255): (255, 255, 255), (0, 0, 0): (0, 0, 0)}


def pixels(image):
    return image.get_flattened_data() if hasattr(image, "get_flattened_data") else image.getdata()


def differing_row_ranges(counts):
    start = None
    total = 0
    for row, count in enumerate([*counts, 0]):
        if count:
            if start is None:
                start = row
            total += count
        elif start is not None:
            yield start, row - 1, total
            start, total = None, 0


def best_alignment(expected, actual, size, radius=2):
    """Compare shifts over the same interior area so borders cannot bias the result."""
    width, height = size
    scores = {}
    for dy in range(-radius, radius + 1):
        for dx in range(-radius, radius + 1):
            scores[dx, dy] = sum(
                expected[y * width + x] != actual[(y + dy) * width + x + dx]
                for y in range(radius, height - radius)
                for x in range(radius, width - radius))
    shift = min(scores, key=lambda p: (scores[p], abs(p[0]) + abs(p[1])))
    return shift, scores[(0, 0)], scores[shift]


def revision_matches(blob, revision_b, actual):
    """Classify only pixels where the two hardware references differ."""
    counts = {"blob": 0, "B": 0, "neither": 0}
    for original, revised, rendered in zip(blob, revision_b, actual, strict=True):
        if original != revised:
            key = "blob" if rendered == original else "B" if rendered == revised else "neither"
            counts[key] += 1
    return counts


def row_alignments(expected, actual, size, radius=4):
    """Find horizontal shifts per scanline using the same interior pixels."""
    width, height = size
    for y in range(height):
        start = y * width
        scores = {dx: sum(expected[start + x] != actual[start + x + dx]
                          for x in range(radius, width - radius))
                  for dx in range(-radius, radius + 1)}
        shift = min(scores, key=lambda dx: (scores[dx], abs(dx)))
        yield y, shift, scores[0], scores[shift]


def save_difference(path, size, expected, actual):
    """Save normalized reference, emulator output, and a red difference mask."""
    width, height = size
    reference = Image.new("RGB", size)
    reference.putdata(expected)
    rendered = Image.new("RGB", size)
    rendered.putdata(actual)
    mask = Image.new("RGB", size)
    mask.putdata([(255, 0, 0) if a != b else (0, 0, 0) for a, b in zip(expected, actual)])
    comparison = Image.new("RGB", (width * 3, height))
    for column, panel in enumerate((reference, rendered, mask)):
        comparison.paste(panel, (column * width, 0))
    comparison.save(path)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--roms", type=Path, default=ROOT / "roms/gameboy/mealybug-tearoom-tests/ppu")
    parser.add_argument("--details", action="store_true", help="show the first eight differing pixel coordinates and colors")
    parser.add_argument("--rows", action="store_true", help="show contiguous differing scanlines and pixel counts")
    parser.add_argument("--alignment", action="store_true", help="compare small image shifts over the common interior")
    parser.add_argument("--row-alignment", action="store_true", help="report scanlines improved by horizontal shifts")
    parser.add_argument("--compare-dmg-b", action="store_true", help="compare DMG-B references with the existing DMG model experimentally")
    parser.add_argument("--revision-diff", action="store_true", help="classify pixels that differ between DMG-blob and DMG-B references")
    parser.add_argument("--diff-dir", type=Path, help="save reference, rendered frame and difference mask as PNGs")
    parser.add_argument("--match", default="*", help="glob matching ROM names without .gb, e.g. m3_wx_6_change")
    baseline = parser.add_mutually_exclusive_group()
    baseline.add_argument("--baseline", type=Path, help="fail if any frame regresses against this baseline")
    baseline.add_argument("--record-baseline", type=Path, help="write current pixel counts and unavailable references")
    args = parser.parse_args()
    if args.revision_diff:
        args.compare_dmg_b = True
    if args.match != "*" and (args.baseline or args.record_baseline):
        parser.error("baselines require the complete ROM set")
    if args.compare_dmg_b and (args.baseline or args.record_baseline):
        parser.error("experimental DMG-B comparisons cannot be used with baselines")
    roms = args.roms.resolve()
    with tempfile.TemporaryDirectory() as output:
        selected = [rom for rom in roms.glob("*.gb") if fnmatch.fnmatchcase(rom.stem, args.match)]
        if not selected:
            parser.error("no matching ROMs")
        if args.match != "*":
            filtered = Path(output) / "roms"
            filtered.mkdir()
            for rom in selected:
                shutil.copy2(rom, filtered / rom.name)
                for model in ("dmg_blob", "dmg_b", "cgb_c", "cgb_d"):
                    reference = roms / f"{rom.stem}_{model}.png"
                    if reference.exists():
                        shutil.copy2(reference, filtered / reference.name)
            roms = filtered
        frames = Path(output) / "frames"
        env = os.environ.copy()
        env["WPFAPP_MEALYBUG_DIR"] = str(roms)
        env["WPFAPP_MEALYBUG_DUMP"] = str(frames)
        env["WPFAPP_MEALYBUG_DMG_B_PROBE"] = "1" if args.compare_dmg_b else "0"
        subprocess.run(["dotnet", "test", str(PROJECT), "-c", "Release", "--nologo", "-v", "quiet",
                        "--filter", "FullyQualifiedName~MealybugFrameDumpTests"], cwd=ROOT, env=env, check=True)
        exact = total = unavailable = 0
        counts = {}
        missing = []
        for reference in sorted(roms.glob("*.png")):
            if reference.stem.endswith("_dmg_b") and not args.compare_dmg_b:
                unavailable += 1
                missing.append(reference.name)
                print(f"{reference.name}: DMG-B revision is not modeled separately")
                continue
            frame = frames / (reference.stem + ".rgb")
            if not frame.exists():
                unavailable += 1
                missing.append(reference.name)
                timeout = frames / (reference.stem + ".timeout")
                reason = timeout.read_text() if timeout.exists() else "no matching ROM"
                print(f"{reference.name}: {reason}")
                continue
            image = Image.open(reference).convert("RGB")
            if image.size != (160, 144):
                raise ValueError(f"Unexpected reference size: {reference}")
            expected = list(pixels(image))
            if reference.stem.endswith(("_cgb_c", "_cgb_d")):
                unknown = set(expected) - CGB_SHADES.keys()
                if unknown:
                    unavailable += 1
                    missing.append(reference.name)
                    print(f"{reference.name}: unmapped colors {sorted(unknown)}")
                    continue
                expected = [CGB_SHADES[color] for color in expected]
            actual = list(pixels(Image.frombytes("RGB", image.size, frame.read_bytes())))
            if reference.stem.endswith(("_cgb_c", "_cgb_d")):
                actual = [CGB_SHADES.get(color, color) for color in actual]
            if args.revision_diff and reference.stem.endswith("_dmg_b"):
                blob_path = reference.with_name(reference.name.replace("_dmg_b.png", "_dmg_blob.png"))
                if blob_path.exists():
                    with Image.open(blob_path) as blob_image:
                        blob = list(pixels(blob_image.convert("RGB")))
                    counts_by_revision = revision_matches(blob, expected, actual)
                    print(f"  Revision differences: {counts_by_revision}")
            different = 0
            row_counts = [0] * image.height if args.rows else None
            details = []
            bounds = [image.width, image.height, -1, -1]
            for index, (a, b) in enumerate(zip(expected, actual)):
                if a == b:
                    continue
                different += 1
                if row_counts is not None:
                    row_counts[index // image.width] += 1
                if args.details:
                    x, y = index % image.width, index // image.width
                    bounds = [min(bounds[0], x), min(bounds[1], y), max(bounds[2], x), max(bounds[3], y)]
                if args.details and len(details) < 8:
                    details.append(f"({index % image.width}, {index // image.width}): {a} -> {b}")
            total += 1
            counts[reference.name] = different
            exact += different == 0
            print(f"{reference.name}: {different} differing pixels")
            if reference.stem.endswith("_dmg_b"):
                print("  Experimental comparison using the DMG-blob model")
            if args.diff_dir and different:
                args.diff_dir.mkdir(parents=True, exist_ok=True)
                save_difference(args.diff_dir / (reference.stem + ".diff.png"), image.size, expected, actual)
            if args.details and different:
                print(f"  Bounds: ({bounds[0]}, {bounds[1]})..({bounds[2]}, {bounds[3]})")
            if row_counts is not None and different:
                for start, end, count in differing_row_ranges(row_counts):
                    print(f"  Rows {start}..{end}: {count} differing pixels")
            if args.alignment and different:
                (dx, dy), unshifted, shifted = best_alignment(expected, actual, image.size)
                print(f"  Sample offset ({dx}, {dy}): {unshifted} -> {shifted} interior differences")
            if args.row_alignment and different:
                for y, dx, before, after in row_alignments(expected, actual, image.size):
                    if dx and after < before:
                        print(f"  Row {y}: sample offset {dx}, {before} -> {after} interior differences")
            for detail in details:
                print(f"  {detail}")
        print(f"Exact: {exact}/{total}; unavailable: {unavailable}")
        result = {"frames": counts, "unavailable": missing}
        if args.record_baseline:
            if not total:
                raise ValueError("Cannot record an empty baseline")
            args.record_baseline.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
            return 0
        if args.baseline:
            previous = json.loads(args.baseline.read_text(encoding="utf-8"))
            regressions = [name for name, count in counts.items()
                           if (name not in previous["frames"] and name not in previous["unavailable"])
                           or count > previous["frames"].get(name, count)]
            lost = (set(previous["frames"]) | set(previous["unavailable"])) - counts.keys() - set(missing)
            changed_missing = set(missing) - set(previous["unavailable"])
            for name in sorted(set(regressions) | lost | changed_missing):
                print(f"Baseline regression: {name}")
            return int(not total or bool(regressions or lost or changed_missing))
        return int(total == 0 or exact != total or unavailable != 0)


if __name__ == "__main__":
    raise SystemExit(main())
