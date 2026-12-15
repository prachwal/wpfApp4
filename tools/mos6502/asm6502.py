#!/usr/bin/env python3
"""Two-pass assembler for the MOS 6502.

Thin CLI wrapper: the implementation lives in the shared engine
(tools/asm/engine.py) and the CPU definition (tools/asm/mos6502.py).

Usage:
    python tools/mos6502/asm6502.py program.a65 -o program.bin [--listing program.lst]
                                                 [--format bin|hex] [--symbols program.sym]
"""
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(_HERE, '..', 'asm'))

from mos6502 import SPEC, assemble  # noqa: E402  (re-exported for tests)
from engine import AsmError, to_intel_hex  # noqa: E402  (re-exported for tests)

if __name__ == '__main__':
    from engine import run_cli
    sys.exit(run_cli(SPEC))
