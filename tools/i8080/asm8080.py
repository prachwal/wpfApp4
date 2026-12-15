#!/usr/bin/env python3
"""Intel 8080 assembler CLI."""
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(_HERE, '..', 'asm'))

from i8080 import SPEC, assemble  # noqa: E402
from engine import AsmError, run_cli, to_intel_hex  # noqa: E402

if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
