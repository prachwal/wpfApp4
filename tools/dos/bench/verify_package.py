#!/usr/bin/env python3
"""Inventory C:\\TOOLS and run local DOS diagnostics with the headless L4 runner."""
import argparse
import hashlib
import json
import re
import struct
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
sys.path.insert(0, str(HERE.parent / "lib"))
from hdd_add_tree import Fat  # noqa: E402

PROGRAMS = ("LAUTSPRE", "JOYCHECK", "TESTIT", "GBENCH", "JCBENCH4", "3DBENCH", "TOPBENCH")
PATH_KEYS = ("bios", "videoRom", "xtIdeRom", "hardDisk", "floppy")


def inventory(image):
    """Read only the root TOOLS directory of a FAT12/16 partition."""
    fat = Fat(image)
    entry = fat.find(0, b"TOOLS      ")
    if entry is None or not fat.data[entry + 11] & 0x10:
        return {name: None for name in PROGRAMS}
    cluster = struct.unpack_from("<H", fat.data, entry + 26)[0]
    found = {name: None for name in PROGRAMS}
    for offset in fat.entry_offsets(cluster):
        row = fat.data[offset:offset + 32]
        if row[0] == 0:
            break
        if row[0] == 0xE5 or row[11] & 0x18:
            continue
        name = bytes(row[:8]).decode("ascii", "replace").rstrip()
        ext = bytes(row[8:11]).decode("ascii", "replace").rstrip()
        if name not in found or ext not in ("EXE", "COM", "BAT"):
            continue
        if found[name] is not None:
            raise ValueError(f"Ambiguous executable for {name}")
        size = struct.unpack_from("<I", row, 28)[0]
        first = struct.unpack_from("<H", row, 26)[0]
        data = bytearray()
        for block in fat.chain(first):
            pos = fat.data_off + (block - 2) * fat.cluster_bytes
            data.extend(fat.data[pos:pos + fat.cluster_bytes])
        if size == 0 or len(data) < size:
            raise ValueError(f"Invalid file: {name}.{ext}")
        found[name] = {"file": f"{name}.{ext}", "sha256": hashlib.sha256(data[:size]).hexdigest(), "bytes": size}
    return found


def scenario(base, name, file, observe_cycles, timeout_cycles):
    result = dict(base, id="t72-" + name.lower(), requireNonBlank=False)
    command = f"C:\\TOOLS\\{file}" + (" /i" if name == "TOPBENCH" else "")
    steps = [{"text": command}, {"cycles": 1_000_000}, {"text": chr(13)}]
    if name == "TOPBENCH":
        # /i prints the score followed by the individual metric timings.
        steps.append({"waitFor": "3DGame opcode exercise:", "timeoutCycles": timeout_cycles})
        result["expectedText"] = "3DGame opcode exercise:"
    else:
        steps.append({"cycles": observe_cycles})
    steps.append({"capture": "observed"})
    result["steps"] = steps
    return result


def top_score(report):
    match = re.search(r"^Score:[ \t]*(\d+)[ \t]*$", report.get("ScreenText") or "", re.IGNORECASE | re.MULTILINE)
    return int(match.group(1)) if match and int(match.group(1)) > 0 else None


def top_metrics(report):
    labels = {"memory": "Memory", "addressing": "Effective addressing", "opcodes": "Opcode exercise",
              "video": "Vid adapter speed", "gameOpcodes": "3DGame opcode exercise"}
    text = report.get("ScreenText") or ""
    values = {}
    for key, label in labels.items():
        match = re.search(r"^" + re.escape(label) + r":[ \t]*(\d+)[ \t]*(?:\?s|µs|us)[ \t]*$",
                          text, re.IGNORECASE | re.MULTILINE)
        if match:
            values[key] = int(match.group(1))
    return values


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assets", required=True, type=Path, help="L4 scenario base JSON with hardDisk")
    parser.add_argument("--output", required=True, type=Path, help="new or empty output directory")
    parser.add_argument("--program", action="append", choices=PROGRAMS, help="run selected programs (default all)")
    parser.add_argument("--inventory-only", action="store_true")
    parser.add_argument("--observe-cycles", type=int, default=300_000_000)
    parser.add_argument("--timeout-cycles", type=int, default=3_000_000_000)
    parser.add_argument("--runner", type=Path, default=ROOT / "tools/profile-verify/bin/Release/net10.0/profile-verify.dll")
    args = parser.parse_args()
    if args.observe_cycles <= 0 or args.timeout_cycles <= 0:
        parser.error("Cycle budgets must be positive.")
    try:
        base = json.loads(args.assets.read_text(encoding="utf-8-sig"))
        for key in PATH_KEYS:
            if base.get(key) is not None:
                base[key] = str((args.assets.resolve().parent / base[key]).resolve())
        if not base.get("hardDisk"):
            raise ValueError("hardDisk is required")
        found = inventory(base["hardDisk"])
        if args.output.exists() and any(args.output.iterdir()):
            raise ValueError("Output directory must be empty.")
        args.output.mkdir(parents=True, exist_ok=True)
        with open(base["hardDisk"], "rb") as image:
            disk_hash = hashlib.file_digest(image, "sha256").hexdigest()
        selected = set(args.program or PROGRAMS)
        results = {}
        for name in PROGRAMS:
            item = found[name]
            row = results[name] = {"file": item, "status": "missing" if item is None else "not-run"}
            if item is None or name not in selected or args.inventory_only:
                continue
            case = args.output / name
            case.mkdir()
            spec = scenario(base, name, item["file"], args.observe_cycles, args.timeout_cycles)
            spec_path = case / "scenario.json"
            spec_path.write_text(json.dumps(spec, indent=2), encoding="utf-8")
            run = subprocess.run(["dotnet", str(args.runner.resolve()), "game", "--scenario", str(spec_path.resolve()),
                                  "--output", str((case / "run").resolve())], capture_output=True, text=True)
            report_path = case / "run/report.json"
            if not report_path.is_file():
                row.update(status="error", detail=run.stderr.strip() or f"runner exit {run.returncode}")
                continue
            report = json.loads(report_path.read_text(encoding="utf-8"))
            row["runnerVerdict"] = report["Verdict"]
            if run.returncode or report["Verdict"] != "pass":
                row.update(status="fail", detail=report["Detail"])
            elif name == "TOPBENCH":
                score = top_score(report)
                metrics = top_metrics(report)
                row.update(status="pass" if score is not None and len(metrics) == 5 else "inconclusive",
                           score=score, metricMicroseconds=metrics)
            else:
                # These programs can be interactive. A captured screen is evidence for review only.
                row["status"] = "observed"
        summary = {"diskSha256": disk_hash, "programs": results}
        (args.output / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
        if args.inventory_only:
            return 0 if all(found[n] is not None for n in selected) else 1
        return 0 if all(results[n]["status"] == "pass" for n in selected) else 1
    except (OSError, ValueError, KeyError, TypeError, SystemExit) as exc:
        print(str(exc), file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
