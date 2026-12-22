#!/usr/bin/env python3
"""Generate L4 scenarios for explicitly supplied local DOS games."""
import argparse
import json
from pathlib import Path

from install import load_extra


def generate(extra, assets, output, cycles):
    if cycles <= 0:
        raise ValueError("Cycles must be positive")
    games = load_extra(extra)
    if not games:
        raise ValueError("No extra games")
    base = json.loads(assets.read_text(encoding="utf-8"))
    allowed = {"profile", "timing", "bios", "videoRom", "xtIdeRom", "hardDisk",
               "floppy", "bootPrompt", "bootCycles"}
    if not isinstance(base, dict) or set(base) - allowed or not {"profile", "bios", "hardDisk"} <= set(base):
        raise ValueError("Invalid L4 assets")
    for key in ("bios", "videoRom", "xtIdeRom", "hardDisk", "floppy"):
        if key in base:
            if not isinstance(base[key], str) or not base[key]:
                raise ValueError(f"Invalid asset path: {key}")
            base[key] = str((assets.parent / base[key]).resolve())
    base.setdefault("timing", "fast")
    base.setdefault("bootPrompt", "C:\\>")
    base.setdefault("bootCycles", 900000000)
    if output.exists() and any(output.iterdir()):
        raise ValueError("Output directory must be empty")
    output.mkdir(parents=True, exist_ok=True)
    for game, _ in games:
        name = game["id"]
        scenario = {
            **base, "id": name, "requireNonBlank": False,
            "steps": [
                {"text": f"C:\\GAMES\\{name}.BAT\r"},
                {"cycles": cycles},
                {"capture": "game"},
            ],
        }
        if game.get("expectedText"):
            scenario["expectedText"] = game["expectedText"]
        (output / f"{name}.json").write_text(json.dumps(scenario, indent=2) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--extra", type=Path, required=True, help="directory with games.json")
    parser.add_argument("--assets", type=Path, required=True, help="JSON with L4 profile and local media paths")
    parser.add_argument("--output", type=Path, required=True, help="new or empty scenario directory")
    parser.add_argument("--cycles", type=int, default=1200000000, help="guest cycles after launch")
    args = parser.parse_args()
    try:
        generate(args.extra, args.assets, args.output, args.cycles)
    except (OSError, ValueError) as exc:
        parser.exit(1, f"{exc}\n")


if __name__ == "__main__":
    main()
