#!/usr/bin/env python3
"""Motorola 6809 assembler CLI. See tools/asm/m6809.py for operand syntax."""
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(_HERE, '..', 'asm'))

from m6809 import SPEC, assemble  # noqa: E402
from engine import AsmError, run_cli, to_intel_hex  # noqa: E402

if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
