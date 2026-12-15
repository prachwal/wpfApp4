#!/usr/bin/env python3
"""Intel 80486 assembler CLI."""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'asm'))

from assemblers.cpu_80486.assembler import Intel80486  # noqa: E402

if __name__ == '__main__':
    from assemble import main
    sys.exit(main(['80486', *sys.argv[1:]]))
