"""Compare local Mealybug ROMs with their reference PNGs. Requires Pillow and .NET 10."""
import argparse
import fnmatch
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--roms", type=Path, default=ROOT / "roms/gameboy/mealybug-tearoom-tests/ppu")
    parser.add_argument("--details", action="store_true", help="show the first eight differing pixel coordinates and colors")
    parser.add_argument("--match", default="*", help="glob matching ROM names without .gb, e.g. m3_wx_6_change")
    args = parser.parse_args()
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
        subprocess.run(["dotnet", "test", str(PROJECT), "-c", "Release", "--nologo", "-v", "quiet",
                        "--filter", "FullyQualifiedName~MealybugFrameDumpTests"], cwd=ROOT, env=env, check=True)
        exact = total = unavailable = 0
        for reference in sorted(roms.glob("*.png")):
            if reference.stem.endswith("_dmg_b"):
                unavailable += 1
                print(f"{reference.name}: DMG-B revision is not modeled separately")
                continue
            frame = frames / (reference.stem + ".rgb")
            if not frame.exists():
                unavailable += 1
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
                    print(f"{reference.name}: unmapped colors {sorted(unknown)}")
                    continue
                expected = [CGB_SHADES[color] for color in expected]
            actual = pixels(Image.frombytes("RGB", image.size, frame.read_bytes()))
            different = 0
            details = []
            for index, (a, b) in enumerate(zip(expected, actual)):
                if a == b:
                    continue
                different += 1
                if args.details and len(details) < 8:
                    details.append(f"({index % image.width}, {index // image.width}): {a} -> {b}")
            total += 1
            exact += different == 0
            print(f"{reference.name}: {different} differing pixels")
            for detail in details:
                print(f"  {detail}")
        print(f"Exact: {exact}/{total}; unavailable: {unavailable}")
        return int(total == 0 or exact != total or unavailable != 0)


if __name__ == "__main__":
    raise SystemExit(main())
