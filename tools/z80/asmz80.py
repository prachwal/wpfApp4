#!/usr/bin/env python3
"""Zilog Z80 assembler CLI."""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'asm'))

from z80 import SPEC  # noqa: E402
from engine import run_cli  # noqa: E402

if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
