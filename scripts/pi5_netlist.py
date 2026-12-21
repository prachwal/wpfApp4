"""Validate evidence-labelled logical endpoints and export a Graphviz netlist."""

import argparse
from collections import defaultdict
import csv
import json
from pathlib import Path
import re

CONFIDENCE = ("confirmed", "inferred", "unknown")
PPI_ENDPOINTS = tuple(f"8255.P{port}{bit}" for port in "ABC" for bit in range(8)) + tuple(
    "8255." + pin for pin in ("CS#", "RD#", "WR#", "A0", "A1", "RESET", "VCC", "GND"))
PIN = re.compile(r"[A-Za-z0-9_][A-Za-z0-9_.:/#-]*\Z")


def report(rows):
    confirmed, by_net, pending, seen = defaultdict(set), defaultdict(set), [], set()
    for row in rows:
        if set(row) != {"net", "pin", "source", "confidence"} or any(v is None for v in row.values()):
            raise ValueError("Expected net,pin,source,confidence")
        net, pin, source, confidence = (row[k].strip() for k in ("net", "pin", "source", "confidence"))
        if confidence not in CONFIDENCE or not PIN.fullmatch(pin) or not source:
            raise ValueError(f"Invalid evidence row: {row}")
        if (net and not PIN.fullmatch(net)) or (confidence != "unknown" and not net):
            raise ValueError(f"Invalid net for {pin}")
        key = (net, pin, source, confidence)
        if key in seen:
            raise ValueError(f"Duplicate evidence row: {pin}")
        seen.add(key)
        if confidence == "confirmed":
            confirmed[pin].add(net)
            by_net[net].add(pin)
        else:
            pending.append(dict(zip(("net", "pin", "source", "confidence"), key)))
    conflicts = {pin: sorted(nets) for pin, nets in sorted(confirmed.items()) if len(nets) > 1}
    return {"confirmed_nets": {n: sorted(p) for n, p in sorted(by_net.items())},
            "conflicts": conflicts, "unconfirmed": sorted(pending, key=lambda r: (r["pin"], r["net"], r["source"])),
            "unconfirmed_8255": sorted(set(PPI_ENDPOINTS) - confirmed.keys()),
            "electrical_mapping": "partial"}


def dot(result):
    quote = json.dumps
    lines = ["graph PI5 {"]
    for net, pins in result["confirmed_nets"].items():
        node = quote("net:" + net)
        lines.append(f"  {node} [label={quote(net)}, shape=diamond];")
        for pin in pins:
            lines.append(f"  {node} -- {quote('pin:' + pin)};")
    for row in result["unconfirmed"]:
        pin = quote("pin:" + row["pin"])
        if row["net"]:
            node = quote("net:" + row["net"])
            lines.append(f"  {node} [label={quote(row['net'])}, shape=diamond];")
            lines.append(f"  {node} -- {pin} [style=dashed, label={quote(row['confidence'])}];")
        else:
            lines.append(f"  {pin} [style=dashed];")
    return "\n".join([*lines, "}", ""])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path)
    parser.add_argument("--dot", type=Path, help="Create a new DOT file")
    args = parser.parse_args()
    try:
        with args.csv.open(encoding="utf-8-sig", newline="") as source:
            reader = csv.DictReader(source)
            if reader.fieldnames != ["net", "pin", "source", "confidence"]:
                raise ValueError("Expected CSV header net,pin,source,confidence")
            result = report(reader)
        if args.dot:
            with args.dot.open("x", encoding="utf-8") as output:
                output.write(dot(result))
        print(json.dumps(result, indent=2, sort_keys=True))
        return int(bool(result["conflicts"]))
    except (OSError, ValueError, csv.Error) as error:
        parser.error(str(error))


if __name__ == "__main__":
    raise SystemExit(main())
