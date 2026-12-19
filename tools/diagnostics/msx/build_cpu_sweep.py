"""Build the MSX-DOS V9938 CPU VRAM spacing probe."""

import argparse
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "asm"))
from assemblers.cpu_z80.assembler import assemble


def source():
    lines = [(HERE / "cpu-vram-sweep.asm").read_text(encoding="utf-8")]
    lines += ["phase_sled:"] + ["NOP"] * 35 + ["phase_end: RET", "write_table:",
              "DW " + ",".join(f"write{i}" for i in range(9))]
    for delay in range(9):
        lines += [f"write{delay}: OUT (98H),A"] + ["NOP"] * delay + ["OUT (98H),A", "RET"]
    lines.append("records:")
    for screen, r0 in ((5, 6), (6, 8), (7, 10), (8, 14)):
        for mask in (0, 2):
            for delay in range(9):
                for phase in range(8):
                    lines.append(f"DB {48 + screen},{r0},{mask},{delay},{phase},0,0")
    lines.append("DB 0")
    return "\n".join(lines)


def build():
    image = assemble(source())[0]
    return image[0x100:]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_bytes(build())
