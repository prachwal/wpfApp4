"""Generate nominal FDX timing traces or analyze normalized edge captures."""

import argparse
import json
from pathlib import Path
import sys

from material_manifest import fingerprint, write_artifact
from mtx_fdx_timing import analyze, csv_bytes, period_cycles, read_csv, scenarios, simulate


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    generate = commands.add_parser("generate", help="Create synthetic nominal edge CSV")
    generate.add_argument("workspace", type=Path)
    generate.add_argument("name")
    generate.add_argument("--clock-hz", type=int, default=4_000_000)
    generate.add_argument("--rpm", type=int, default=300)
    generate.add_argument("--phase-cycles", type=int, default=0)
    report = commands.add_parser("analyze", help="Correlate edges within each trial")
    report.add_argument("source", type=Path)
    report.add_argument("workspace", type=Path)
    report.add_argument("name")
    report.add_argument("--kind", choices=("synthetic_fixture", "emulator_capture", "hardware_capture"), required=True)
    report.add_argument("--resolution-ns", type=int)
    report.add_argument("--drive", choices=("5", "8", "unknown"), default="unknown",
                        help="Initial selected drive when the capture has no SELECT marker")
    report.add_argument("--source-url", default="unknown")
    report.add_argument("--notes", default="unknown", help="Drive, board, polarity and measurement notes")
    args = parser.parse_args()
    try:
        if args.command == "generate":
            period = period_cycles(args.clock_hz, args.rpm)
            cases = scenarios(period, args.phase_cycles)
            data = csv_bytes({name: simulate(events, period, args.phase_cycles)
                              for name, events in cases.items()}, args.clock_hz)
            kind, digest = "synthetic_fixture", "unknown"
            parameters = {"clock_hz": args.clock_hz, "rpm": args.rpm, "phase_cycles": args.phase_cycles,
                          "initial_drives": "0=5.25 inch,1=8 inch,both present; drive 0 enabled",
                          "same_cycle_order": "INDEX/expiry before CPU stimulus"}
            extension = ".csv"
        else:
            source = args.source.read_bytes()
            data = (json.dumps(analyze(read_csv(source), args.resolution_ns, args.drive),
                               sort_keys=True, indent=2) + "\n").encode()
            kind, digest = args.kind, fingerprint(source)["sha256"]
            parameters = {"resolution_ns": args.resolution_ns, "drive": args.drive,
                          "notes": args.notes, "format": "FDX edge report"}
            extension = ".json"
        sidecar = write_artifact(args.workspace, args.name + extension, data, kind=kind, device="MTX FDX",
                                 source_url=args.source_url if args.command == "analyze" else "unknown",
                                 source_sha256=digest, parameters=parameters, generator_version="fdx-timing/1",
                                 limitations=["Edge analysis does not determine analogue E2/E3 timing or component values."])
        print(sidecar)
    except (OSError, ValueError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
