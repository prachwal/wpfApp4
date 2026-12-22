#!/usr/bin/env python3
"""Install game launchers on a new copy of a DOS FAT HDD image."""
import argparse
import json
import re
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


def load_extra(root):
    """Read an explicit local game list and validate DOS names before copying."""
    manifest = root / "games.json"
    if manifest.is_symlink():
        raise ValueError("Extra manifest must not be a symlink")
    games = json.loads(manifest.read_text(encoding="utf-8"))
    if not isinstance(games, list):
        raise ValueError("Extra games must be a list")
    seen = set(GAMES) | {"GAMEMODE", "MENU", "GHELP"}
    result = []
    for game in games:
        if not isinstance(game, dict) or set(game) - {"id", "executable", "arguments", "expectedText"}:
            raise ValueError("Invalid extra game entry")
        name, exe = game.get("id"), game.get("executable")
        args = game.get("arguments", [])
        if not isinstance(name, str) or not re.fullmatch(r"[A-Z0-9_~-]{1,8}", name) or name in seen:
            raise ValueError(f"Invalid or duplicate extra game id: {name}")
        if not isinstance(exe, str) or not re.fullmatch(r"[A-Z0-9_~-]{1,8}[.](EXE|COM|BAT)", exe):
            raise ValueError(f"Invalid executable: {exe}")
        if not isinstance(args, list) or any(
            not isinstance(arg, str) or not re.fullmatch(r"[A-Za-z0-9_./:-]+", arg) for arg in args
        ) or len(" ".join([exe, *args])) > 126:
            raise ValueError(f"Invalid DOS arguments: {name}")
        if "expectedText" in game and not isinstance(game["expectedText"], str):
            raise ValueError(f"Invalid expectedText: {name}")
        folder = root / name
        entries = []

        def visit(path, parts):
            if path.is_symlink() or not path.is_dir():
                raise ValueError(f"Invalid extra directory: {path}")
            names = set()
            for child in sorted(path.iterdir(), key=lambda p: p.name.upper()):
                short = child.name.upper()
                if child.is_symlink() or not re.fullmatch(r"[A-Z0-9_~-]{1,8}([.][A-Z0-9_~-]{1,3})?", short) or short in names:
                    raise ValueError(f"Invalid or duplicate DOS name: {child}")
                names.add(short)
                relative = (*parts, short)
                if child.is_dir():
                    entries.append((relative, None))
                    visit(child, relative)
                elif child.is_file():
                    entries.append((relative, child))
                else:
                    raise ValueError(f"Invalid extra file: {child}")

        visit(folder, ())
        if not any(parts == (exe,) and path is not None for parts, path in entries):
            raise ValueError(f"Missing executable: {name}/{exe}")
        seen.add(name)
        result.append((game, entries))
    return result


def install(source, destination, extra=None):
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
    extras = load_extra(extra) if extra is not None else []
    if not installed and not extras:
        raise ValueError("No supported games found")
    for game, entries in extras:
        name = game["id"]
        if fat.find(games, short_name(name)) is not None or fat.find(games, short_name(name + ".BAT")) is not None:
            raise ValueError(f"Extra game already exists: {name}")
        folders = {(): fat.mkdir(games, short_name(name))}
        for parts, path in entries:
            parent = folders[parts[:-1]]
            if path is None:
                folders[parts] = fat.mkdir(parent, short_name(parts[-1]))
            else:
                fat.put_file(parent, short_name(parts[-1]), path.read_bytes())
        command = " ".join([game["executable"], *game.get("arguments", [])])
        content = f"@ECHO OFF\r\nCD \\GAMES\\{name}\r\n{command}\r\nCD \\GAMES\r\n"
        fat.put_file(games, short_name(name + ".BAT"), content.encode("ascii"))
        installed.append(name)
    for name in ["GAMEMODE", "MENU", "GHELP", *[n for n in installed if n in GAMES]]:
        content = (HERE / f"{name}.BAT").read_text(encoding="ascii")
        fat.put_file(games, short_name(f"{name}.BAT"), content.replace("\n", "\r\n").encode("ascii"))
    with destination.open("xb") as output:
        output.write(fat.data)
    return installed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="existing FAT12/16 HDD image, read only")
    parser.add_argument("destination", type=Path, help="new output image")
    parser.add_argument("--extra", type=Path, help="local directory containing games.json and DOS game folders")
    args = parser.parse_args()
    try:
        installed = install(args.source, args.destination, args.extra)
    except (OSError, ValueError, SystemExit) as exc:
        parser.exit(1, f"{exc}\n")
    print("Installed: " + ", ".join(installed))


if __name__ == "__main__":
    main()
