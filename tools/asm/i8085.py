#!/usr/bin/env python3
"""Intel 8085 assembler definition for the shared two-pass engine."""
from __future__ import annotations

import sys

from engine import run_cli
from i8080 import Intel8080


class Intel8085(Intel8080):
    name = 'Intel 8085'
    fixed = {**Intel8080.fixed, 'RIM': 0x20, 'SIM': 0x30}
    known_words = Intel8080.known_words | {'RIM', 'SIM'}


SPEC = Intel8085()


def assemble(source: str, source_name: str = 'source', base_dir: str = ''):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
