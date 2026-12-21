"""Render candidate Sord BASIC-F ESC K graphics without interpreting unknown bytes."""

import argparse
import json
from pathlib import Path
import sys

from material_manifest import fingerprint, write_artifact
from sord_pt5 import parse, pixels, png


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Local raw printer stream")
    parser.add_argument("workspace", type=Path, help="Initialized material workspace outside the repository")
    parser.add_argument("name", help="Output filename prefix")
    parser.add_argument("--kind", choices=("synthetic_fixture", "emulator_capture"), required=True)
    parser.add_argument("--source-url", default="unknown")
    args = parser.parse_args()
    try:
        source = args.source.read_bytes()
        tokens = parse(source)
        digest = fingerprint(source)["sha256"]
        common = dict(kind=args.kind, device="Sord M5 PT-5", source_url=args.source_url,
                      source_sha256=digest, generator_version="sord-pt5-preview/1",
                      limitations=["Candidate ESC K graphics only; unknown bytes remain opaque.",
                                   "No physical PT-5 geometry or timing has been measured."])
        encoded = "".join(json.dumps(t, sort_keys=True, separators=(",", ":")) + "\n" for t in tokens).encode()
        images = []
        for msb in (True, False):
            width, height, ink = pixels(tokens, msb)
            images.append(("msb" if msb else "lsb", png(width, height, ink)))
        print(write_artifact(args.workspace, args.name + ".jsonl", encoded,
                             parameters={"format": "lossless_tokens"}, **common))
        for order, image in images:
            print(write_artifact(args.workspace, args.name + "-" + order + ".png", image,
                                 parameters={"bit_order": order, "pixels_per_dot": 1,
                                             "cr_lf": "C# preview cursor spacing"}, **common))
    except (OSError, ValueError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
