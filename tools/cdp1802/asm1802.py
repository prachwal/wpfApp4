#!/usr/bin/env python3
"""Two-pass assembler for the base RCA CDP1802 instruction set.

Thin CLI wrapper: the implementation lives in the shared engine
(tools/asm/engine.py) and the CPU definition (tools/asm/cdp1802.py).
The old single-file version remains in git history.

Usage:
    python tools/cdp1802/asm1802.py program.a90 -o program.bin [--listing program.lst]
                                             [--format bin|hex] [--symbols program.sym]

See tools/asm/cdp1802.py for the supported syntax (directives, SCRT macros,
alternate mnemonics) and tools/asm/engine.py for the shared machinery.
"""
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(_HERE, '..', 'asm'))

from assemblers.cpu_1802.assembler import SPEC, assemble  # noqa: E402  (re-exported for tests)
from engine import AsmError, to_intel_hex  # noqa: E402  (re-exported for tests)

if __name__ == '__main__':
    from assemble import main
    sys.exit(main(['1802', *sys.argv[1:]]))
