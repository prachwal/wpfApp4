#!/usr/bin/env python3
"""Intel 80486 assembler CLI."""
import argparse
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'asm'))

from engine import run_cli  # noqa: E402
from i80486 import Intel80486  # noqa: E402

if __name__ == '__main__':
    parser = argparse.ArgumentParser(add_help=False, allow_abbrev=False)
    parser.add_argument('--bits', type=int, choices=(16, 32), default=32)
    options, remaining = parser.parse_known_args()
    sys.exit(run_cli(Intel80486(options.bits), remaining))
