"""Verify manifests and summarize a complete local BASIC-F control capture."""

import argparse
import json
from pathlib import Path

from material_manifest import verify_artifact
from sord_pt5_cases import LIST_CASES, OUTPUT_CASES
from sord_pt5_summary import check_listing, check_output, summarize


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("captures", type=Path, help="Workspace captures directory")
    parser.add_argument("name", help="Capture prefix passed to capture-sord-pt5.py")
    args = parser.parse_args()
    report = {}
    for case, source in LIST_CASES:
        streams = {}
        for mode in ("prt", "pri"):
            path = args.captures / f"{args.name}-{case}-{mode}.bin"
            manifest = verify_artifact(path.with_suffix(".bin.json"))
            if manifest["kind"] != "emulator_capture":
                raise ValueError("Expected emulator capture")
            streams[mode] = path.read_bytes()
        check_listing(source, streams["prt"], streams["pri"])
        report[case] = {mode: summarize(data) for mode, data in streams.items()}
    for case, count, code in OUTPUT_CASES:
        report[case] = {}
        streams = {}
        for mode in ("prt", "pri"):
            path = args.captures / f"{args.name}-{case}-{mode}.bin"
            manifest = verify_artifact(path.with_suffix(".bin.json"))
            if manifest["kind"] != "emulator_capture":
                raise ValueError("Expected emulator capture")
            streams[mode] = path.read_bytes()
            report[case][mode] = summarize(streams[mode])
        check_output(count, code, streams["prt"], streams["pri"])
    for letter in ("a", "b"):
        if report[f"char-{letter}"]["pri"]["last_block"] != report[f"code-{letter}"]["pri"]["first_block"]:
            raise ValueError(f"LIST and PRINT# glyphs differ for {letter}")
    glyph = report["code-a"]["pri"]["first_block"]
    for case, _, code in OUTPUT_CASES:
        if code == 65 and (report[case]["pri"]["first_block"] != glyph
                           or report[case]["pri"]["last_block"] != glyph):
            raise ValueError(f"Unexpected repeated glyph for {case}")
    print(json.dumps(report, indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
