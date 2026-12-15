#!/usr/bin/env python3
"""Game Boy SM83 assembler CLI."""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'asm'))

from assemblers.cpu_sm83.assembler import SPEC  # noqa: E402

if __name__ == '__main__':
    from assemble import main
    sys.exit(main(['sm83', *sys.argv[1:]]))
