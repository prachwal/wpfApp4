"""Compare complete PC verification reports with the checked-in regression baseline."""
import argparse
import json
import math
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
BASELINE = ROOT / "machines/verification"
PROFILES = ("ibm-pc-5160", "ibm-ps2-30", "ibm-pc-5170")
CONFIG = ("Id", "Timing", "Board", "Cpu", "BusBits", "ClockHz", "RamKb", "ConfigurationSha256")


def scores(report):
    if report.get("L0") != "pass" or report.get("L2") != "pass":
        raise ValueError("L0 and L2 must pass")
    if not report.get("ConfigurationSha256") or not report.get("Inputs"):
        raise ValueError("Configuration and input hashes are required")
    benchmarks = report.get("Benchmarks", [])
    result = {}
    for bench in benchmarks:
        name, score = bench.get("Name"), bench.get("Score")
        if name in result or isinstance(score, bool) or not isinstance(score, (float, int)) or not math.isfinite(score) or score <= 0:
            raise ValueError("Invalid benchmark")
        result[name] = score
    if set(result) != {"Dhrystone", "Landmark"}:
        raise ValueError("Both Dhrystone and Landmark are required")
    return result


def compare(actual, baseline, tolerance=0.05):
    if not math.isfinite(tolerance) or not 0 <= tolerance < 1:
        raise ValueError("Invalid tolerance")
    if any(key not in actual or key not in baseline or actual[key] != baseline[key] for key in CONFIG):
        raise ValueError("Configuration or timing differs")
    if not baseline.get("ConfigurationSha256") or actual.get("L0") != "pass" or baseline.get("L0") != "pass":
        raise ValueError("L0 and configuration hash are required")
    if baseline.get("L2") == "skipped":
        if actual.get("L2") != "skipped":
            raise ValueError("L0-only baseline requires an L0-only report")
        return []
    a, b = scores(actual), scores(baseline)
    if actual["Inputs"] != baseline["Inputs"]:
        raise ValueError("Input hashes differ")
    return [f"{name}: {a[name]} versus {b[name]}" for name in a
            if abs(a[name] - b[name]) > b[name] * tolerance]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--actual", type=Path, required=True, help="directory of verifier JSON reports")
    parser.add_argument("--baseline", type=Path, default=BASELINE)
    parser.add_argument("--tolerance", type=float, default=0.05)
    args = parser.parse_args()
    errors = []
    try:
        for profile in PROFILES:
            def read(directory):
                return json.loads((directory / f"{profile}.json").read_text(encoding="utf-8-sig"))
            actual, baseline = read(args.actual), read(args.baseline)
            if actual.get("Id") != profile or baseline.get("Id") != profile:
                raise ValueError(f"Wrong profile in {profile}.json")
            errors.extend(f"{profile}: {error}" for error in compare(actual, baseline, args.tolerance))
    except (OSError, ValueError, TypeError, KeyError) as error:
        print(error, file=sys.stderr)
        return 2
    print("\n".join(errors) if errors else "All PC baselines match.")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
