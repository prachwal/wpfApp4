"""Independent 8255 mode-2 logical handshake vectors; PI-5 wiring is unverified."""

import argparse
from copy import deepcopy
import json
from pathlib import Path

# These are 8255 logical port assignments from the datasheet, not a PI-5 pinout.
CHIP_SIGNALS = {"stb": {"port": "C", "bit": 4, "active_low": True},
                "ack": {"port": "C", "bit": 6, "active_low": True}}


def wire_level(signal, asserted, wiring):
    entry = wiring.get(signal) if isinstance(wiring, dict) else None
    if (not isinstance(entry, dict) or entry.get("port") != "C" or type(entry.get("bit")) is not int
            or not 0 <= entry["bit"] < 8 or type(entry.get("active_low")) is not bool):
        raise ValueError("Expected a Port C bit and boolean polarity")
    return {"port": entry["port"], "bit": entry["bit"], "level": int(asserted != entry["active_low"])}


class Mode2:
    """Logical handshake rules from the Intel 8255A mode-2 description."""

    def __init__(self):
        self.reset()

    def reset(self):
        self.mode = 0x9b
        self.stb = self.ack = 1
        self.ibf = self.full = self.intr_in = self.intr_out = False
        self.inte_in = self.inte_out = False
        self.input = self.latch = self.output = 0

    def status(self):
        if self.mode != 0xc0:
            return 0xf8
        return ((not self.full) << 7) | (self.ack << 6) | (self.ibf << 5) | (self.stb << 4) | (
            (self.intr_in or self.intr_out) << 3)

    def run(self, op, value=None):
        result = None
        if op == "reset":
            self.reset()
        elif op == "mode":
            self.mode = value
            self.ibf = self.full = self.intr_in = self.intr_out = False
            self.inte_in = self.inte_out = False
            self.latch = self.output = 0
        elif op == "bsr":
            bit, set_bit = value >> 1, bool(value & 1)
            if bit == 4:
                self.inte_in = set_bit
            elif bit == 6:
                self.inte_out = set_bit
        elif op == "write":
            self.output, self.full, self.intr_out = value, True, False
        elif op == "input":
            self.input = value
        elif op == "stb":
            self.stb = int(not value)
            if value:
                self.latch, self.ibf = self.input, True
            elif self.ibf and self.inte_in:
                self.intr_in = True
        elif op == "ack":
            self.ack = int(not value)
            if value:
                self.full = False
            elif not self.full and self.inte_out:
                self.intr_out = True
        elif op == "read":
            result = self.latch
            self.ibf = self.intr_in = False
        elif op not in ("save", "restore"):
            raise ValueError(f"Unknown operation {op}")
        return result


def vectors(wiring=CHIP_SIGNALS):
    # Cycle numbers are synthetic ordering markers, not measured durations.
    cases = {
        "host_to_device": [("mode", 0xc0), ("bsr", 0x0d), ("write", 0x55), ("ack", True),
                           ("ack", False), ("write", 0xaa), ("ack", True), ("ack", False)],
        "device_to_host": [("mode", 0xc0), ("bsr", 0x09), ("input", 0x42), ("stb", True),
                           ("stb", False), ("read", None)],
        "both_and_restore": [("mode", 0xc0), ("bsr", 0x09), ("bsr", 0x0d), ("write", 0x31),
                             ("input", 0x22), ("stb", True), ("stb", False), ("save", None),
                             ("ack", True), ("ack", False), ("read", None), ("restore", None),
                             ("read", None), ("ack", True), ("ack", False)],
        "no_ack_and_double_strobe": [("mode", 0xc0), ("write", 0x10), ("input", 0x11),
                                    ("stb", True), ("stb", False), ("input", 0x12),
                                    ("stb", True), ("stb", False), ("read", None),
                                    ("mode", 0x9b), ("reset", None)],
        "interrupt_mask": [("mode", 0xc0), ("bsr", 0x09), ("bsr", 0x08), ("input", 0x44),
                           ("stb", True), ("stb", False), ("read", None), ("mode", 0xc0)],
    }
    output = []
    for name, steps in cases.items():
        model, saved, trace = Mode2(), None, []
        for cycle, (op, value) in enumerate(steps):
            wire = wire_level(op, value, wiring) if op in CHIP_SIGNALS else None
            if op == "save":
                saved = deepcopy(model)
            elif op == "restore":
                if saved is None:
                    raise ValueError("No saved state")
                model = deepcopy(saved)
            result = model.run(op, value)
            io = None
            if op in ("mode", "bsr", "write", "read"):
                io = {"side": "host", "port": 3 if op in ("mode", "bsr") else 0,
                      "direction": "read" if op == "read" else "write",
                      "byte": result if op == "read" else value}
            elif op == "input":
                io = {"side": "peripheral", "port": "A", "direction": "write", "byte": value}
            trace.append({"cycle": cycle, "op": op, "value": value, "wire": wire,
                          "io": io, "signals": {"stb": model.stb, "ack": model.ack,
                                                "ibf": model.ibf, "obf_n": not model.full,
                                                "intr": model.intr_in or model.intr_out},
                          "pc_mask": 0xf8, "pc": model.status(), "read": result})
        output.append({"name": name, "steps": trace})
    return output


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--wiring", type=Path, help="Explicit logical signal to Port C mapping JSON")
    args = parser.parse_args()
    try:
        wiring = json.loads(args.wiring.read_text(encoding="utf-8")) if args.wiring else CHIP_SIGNALS
        print(json.dumps({"scope": "synthetic 8255 mode 2, not PI-5 electrical capture",
                          "wiring": wiring, "cases": vectors(wiring)}, indent=2))
    except (OSError, ValueError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
