#!/usr/bin/env python3
"""Intel 8085 assembler CLI."""
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(_HERE, '..', 'asm'))

from assemblers.cpu_8085.assembler import SPEC, assemble  # noqa: E402
from engine import AsmError, to_intel_hex  # noqa: E402

if __name__ == '__main__':
    from assemble import main
    sys.exit(main(['8085', *sys.argv[1:]]))
