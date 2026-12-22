#!/usr/bin/env python3
"""Install game launchers on a new copy of a DOS FAT HDD image."""
import argparse
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "lib"))
from hdd_add_tree import Fat  # noqa: E402

GAMES = {
    "POP": ("PRINCE.EXE", "SETUP.EXE"),
    "POP2": ("PRINCE.EXE", "SETUP.EXE"),
    "POP4D": ("4D_PRIN.EXE",),
    "WOLF3D": ("WOLF3D.EXE",),
    "KEEN1": ("KEEN1.EXE",),
    "TESTDRV": ("TD.EXE", "TDCGA.EXE", "TDEGA.EXE"),
    "LEMMINGS": ("AUTODET.EXE", "CGALEMMI.EXE", "VGALEMMI.EXE"),
    "MI2": ("MONKEY2.EXE",),
    "ANOTHER": ("WORLD.EXE",),
    "DEFENDER": ("DEFENDER.COM",),
    "TETRIS": ("TETRIS.BAT", "CTETRIS.EXE", "ETETRIS.EXE"),
}


def short_name(name):
    base, _, ext = name.partition(".")
    return base.ljust(8).encode("ascii") + ext.ljust(3).encode("ascii")


def directory(fat, parent, name):
    import struct

    offset = fat.find(parent, short_name(name))
    if offset is None or not fat.data[offset + 11] & 0x10:
        return None
    return struct.unpack_from("<H", fat.data, offset + 26)[0]


def install(source, destination):
    if destination.exists():
        raise ValueError("Destination must be a new file")
    fat = Fat(source)
    games = directory(fat, 0, "GAMES")
    if games is None:
        raise ValueError("No GAMES directory")
    installed = []
    for game, files in GAMES.items():
        folder = directory(fat, games, game)
        if folder is None:
            continue
        for name in files:
            if fat.find(folder, short_name(name)) is None:
                raise ValueError(f"Incomplete game: GAMES/{game}/{name}")
        installed.append(game)
    if not installed:
        raise ValueError("No supported games found")
    for name in ["GAMEMODE", "MENU", "GHELP", *installed]:
        content = (HERE / f"{name}.BAT").read_text(encoding="ascii")
        fat.put_file(games, short_name(f"{name}.BAT"), content.replace("\n", "\r\n").encode("ascii"))
    with destination.open("xb") as output:
        output.write(fat.data)
    return installed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="existing FAT12/16 HDD image, read only")
    parser.add_argument("destination", type=Path, help="new output image")
    args = parser.parse_args()
    try:
        installed = install(args.source, args.destination)
    except (OSError, ValueError, SystemExit) as exc:
        parser.exit(1, f"{exc}\n")
    print("Installed: " + ", ".join(installed))


if __name__ == "__main__":
    main()
