#!/usr/bin/env python3
"""Assemble a source file for a selected processor."""
import argparse
import sys

from engine import run_cli
from assemblers.cpu_1802.assembler import SPEC as cdp1802
from assemblers.cpu_6502.assembler import SPEC as mos6502
from assemblers.cpu_8080.assembler import SPEC as i8080
from assemblers.cpu_8085.assembler import SPEC as i8085
from assemblers.cpu_8086.assembler import SPEC as i8086
from assemblers.cpu_80286.assembler import SPEC as i80286
from assemblers.cpu_80386.assembler import Intel80386
from assemblers.cpu_80486.assembler import Intel80486
from assemblers.cpu_68000.assembler import SPEC as m68000
from assemblers.cpu_6809.assembler import SPEC as m6809
from assemblers.cpu_sm83.assembler import SPEC as sm83
from assemblers.cpu_z80.assembler import SPEC as z80

CPUS = {
    '1802': cdp1802, '6502': mos6502, '8080': i8080, '8085': i8085,
    '8086': i8086, '80286': i80286, '80386': Intel80386, '80486': Intel80486,
    '68000': m68000, '6809': m6809, 'sm83': sm83, 'z80': z80,
}


def main(argv=None):
    parser = argparse.ArgumentParser(
        add_help=False, allow_abbrev=False,
        description='Select a CPU, then pass the source and output options.',
        usage='%(prog)s CPU SOURCE -o OUTPUT [options]',
        epilog='CPUs: ' + ', '.join(CPUS) + '. Use CPU --help for output options. '
               '--bits 16|32 applies to 80386 and 80486.')
    parser.add_argument('cpu', choices=CPUS)
    parser.add_argument('--bits', type=int, choices=(16, 32), default=None)
    if argv is None:
        argv = sys.argv[1:]
    if not argv or argv[0] in ('-h', '--help'):
        parser.print_help()
        return 0 if argv else 2
    options, remaining = parser.parse_known_args(argv)
    cpu = CPUS[options.cpu]
    if options.bits is not None and options.cpu not in ('80386', '80486'):
        parser.error('--bits applies only to 80386 and 80486')
    if options.cpu in ('80386', '80486'):
        cpu = cpu(options.bits or 32)
    return run_cli(cpu, remaining)


if __name__ == '__main__':
    sys.exit(main())
