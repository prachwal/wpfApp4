"""Verify local Sord/MTX material hashes. Never downloads or extracts files."""

import argparse
import hashlib
import io
import json
from pathlib import Path
import zipfile
import zlib

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "docs/emulation/plans/peripheral-gaps/sord-mtx-materials.json"


def read_material(entry):
    base = ROOT if entry["location"] == "repo" else Path.home() / "Downloads"
    data = (base / entry["path"]).read_bytes()
    for member in entry.get("members", []):
        with zipfile.ZipFile(io.BytesIO(data)) as archive:
            matches = [name for name in archive.namelist() if name == member or name.endswith("/" + member)]
            if len(matches) != 1:
                raise ValueError(f"Expected one archive member {member!r}, found {len(matches)}")
            data = archive.read(matches[0])
    return {
        "size": len(data),
        "crc32": f"{zlib.crc32(data):08X}",
        "sha1": hashlib.sha1(data).hexdigest().upper(),
        "sha256": hashlib.sha256(data).hexdigest().upper(),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--inventory", action="store_true", help="Print measured hashes as JSON")
    args = parser.parse_args()
    entries = json.loads(MANIFEST.read_text(encoding="utf-8"))
    failed = False
    for entry in entries:
        try:
            measured = read_material(entry)
            if args.inventory:
                entry.update(measured)
            elif any(entry.get(key) != value for key, value in measured.items()):
                print(f"MISMATCH {entry['name']}")
                failed = True
            else:
                print(f"OK {entry['name']}")
        except (OSError, ValueError, zipfile.BadZipFile, KeyError) as error:
            if args.inventory:
                raise SystemExit(f"{entry['name']}: {error}") from error
            print(f"UNAVAILABLE {entry['name']}: {error}")
            failed = True
    if args.inventory:
        print(json.dumps(entries, indent=2, ensure_ascii=False))
    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
