"""Compare verifier reports with a separately run black-box emulator."""

import argparse
import json
import math
from pathlib import Path
import subprocess
import sys

CATALOG = Path(__file__).resolve().parents[2] / "machines/references/pc.json"
CONFIG = ("Board", "Cpu", "BusBits", "ClockHz", "RamKb", "Timing")
HASHES = ("biosSha256", "videoSha256", "floppySha256")


def positive(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or value <= 0:
        raise ValueError("Expected a finite positive measurement.")
    return value


def verdict(value, low, high, tolerance):
    value, low, high = map(positive, (value, low, high))
    if low > high or not math.isfinite(tolerance) or not 0 <= tolerance < 1:
        raise ValueError("Invalid range or tolerance.")
    if value < low * (1 - tolerance) or value > high * (1 + tolerance):
        return "fail"
    if (high - low) / ((high + low) / 2) > tolerance:
        return "inconclusive"
    return "pass"


def indexed(reports, key):
    if not isinstance(reports, list) or not reports:
        raise ValueError("Expected a nonempty report list.")
    result = {}
    for report in reports:
        name = report[key]
        if name in result:
            raise ValueError(f"Duplicate {key}: {name}")
        result[name] = report
    return result


def compare(local, oracle, catalog, tolerance):
    if not isinstance(oracle.get("oracle"), str) or not oracle["oracle"].strip() or not isinstance(oracle.get("version"), str) or not oracle["version"].strip():
        raise ValueError("Oracle name and version are required.")
    local_reports = indexed(local, "Id")
    other_reports = indexed(oracle["reports"], "Id")
    if local_reports.keys() != other_reports.keys():
        raise ValueError("Profile sets differ.")
    results = []
    for name, report in local_reports.items():
        other = other_reports[name]
        context = catalog["profiles"][name]
        compatible = (report.get("L2") == other.get("L2") == "pass"
                      and all(key in report and report[key] == other.get(key) for key in CONFIG)
                      and all(report.get("Inputs", {}).get(key) and
                              report["Inputs"][key] == other.get("Inputs", {}).get(key) for key in HASHES))
        if not compatible:
            results.append({"profile": name, "verdict": "inconclusive", "reason": "Configuration, inputs or L2 status differ.", "catalog": context})
            continue
        ours = indexed(report["Benchmarks"], "Name")
        theirs = indexed(other["Benchmarks"], "Name")
        if ours.keys() != theirs.keys():
            results.append({"profile": name, "verdict": "inconclusive", "reason": "Benchmark sets differ.", "catalog": context})
            continue
        metrics = []
        for metric, bench in ours.items():
            reference = theirs[metric]
            low, high = reference.get("Range", [reference.get("Score"), reference.get("Score")])
            score = positive(bench.get("Score"))
            metrics.append({"metric": metric, "score": score, "range": [low, high],
                            "verdict": verdict(score, low, high, tolerance)})
        status = "fail" if any(m["verdict"] == "fail" for m in metrics) else (
            "inconclusive" if any(m["verdict"] == "inconclusive" for m in metrics) else "pass")
        results.append({"profile": name, "verdict": status, "metrics": metrics, "catalog": context})
    return {"oracle": oracle["oracle"], "version": oracle["version"], "tolerance": tolerance, "results": results}


def read_json(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--report", required=True, help="Local verifier JSON report list")
    parser.add_argument("--catalog", default=CATALOG, help="Reference catalog")
    parser.add_argument("--tolerance", type=float, default=0.05, help="Relative tolerance (default 0.05)")
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--oracle-report", help="Black-box oracle JSON envelope")
    group.add_argument("--oracle-command", nargs=argparse.REMAINDER, help="External adapter command and arguments; JSON on stdout")
    parser.add_argument("--output", help="Write comparison JSON to this file")
    args = parser.parse_args()
    try:
        if not math.isfinite(args.tolerance) or not 0 <= args.tolerance < 1:
            raise ValueError("Tolerance must be in [0, 1).")
        if args.oracle_command is not None:
            if not args.oracle_command:
                raise ValueError("Oracle command is empty.")
            run = subprocess.run(args.oracle_command, check=True, capture_output=True, text=True, timeout=600)
            oracle = json.loads(run.stdout)
        else:
            oracle = read_json(args.oracle_report)
        result = compare(read_json(args.report), oracle, read_json(args.catalog), args.tolerance)
        output = json.dumps(result, indent=2, ensure_ascii=False) + "\n"
        if args.output:
            Path(args.output).write_text(output, encoding="utf-8")
        else:
            print(output, end="")
        return 0 if all(r["verdict"] == "pass" for r in result["results"]) else 1
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError) as error:
        print(f"Comparison failed: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
