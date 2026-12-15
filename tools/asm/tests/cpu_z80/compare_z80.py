#!/usr/bin/env python3
"""Compare Z80 encodings with a local Memotech-Bill/Z80Asm checkout."""
import argparse
import pathlib
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_z80 import assembler as z80


def cases():
    yield from ('NOP HALT DI EI EXX DAA CPL CCF SCF RLCA RRCA RLA RRA '
                'NEG RLD RRD RET RETI RETN LDI LDIR LDD LDDR CPI CPIR CPD CPDR '
                'INI INIR IND INDR OUTI OTIR OUTD OTDR').split()
    regs = ('B', 'C', 'D', 'E', 'H', 'L', '(HL)', 'A')
    for dst in regs:
        for src in regs:
            if dst != '(HL)' or src != '(HL)':
                yield f'LD {dst},{src}'
        yield f'LD {dst},165'
        yield f'INC {dst}'
        yield f'DEC {dst}'
        for op in ('ADD A,', 'ADC A,', 'SUB ', 'SBC A,', 'AND ', 'XOR ', 'OR ', 'CP '):
            yield op + dst
        for op in ('RLC', 'RRC', 'RL', 'RR', 'SLA', 'SRA', 'SRL'):
            yield f'{op} {dst}'
        for bit in range(8):
            for op in ('BIT', 'RES', 'SET'):
                yield f'{op} {bit},{dst}'
    for pair in ('BC', 'DE', 'HL', 'SP'):
        yield f'LD {pair},4660'
        yield f'INC {pair}'
        yield f'DEC {pair}'
        yield f'ADD HL,{pair}'
        yield f'ADC HL,{pair}'
        yield f'SBC HL,{pair}'
        yield f'LD (4660),{pair}'
        yield f'LD {pair},(4660)'
    for pair in ('BC', 'DE', 'HL', 'AF'):
        yield f'PUSH {pair}'
        yield f'POP {pair}'
    yield 'EX AF,AF\''
    yield from ('EX DE,HL', 'EX (SP),HL', 'LD SP,HL', 'LD A,(BC)', 'LD A,(DE)',
                'LD (BC),A', 'LD (DE),A', 'LD A,(4660)', 'LD (4660),A',
                'LD A,I', 'LD A,R', 'LD I,A', 'LD R,A',
                'IN A,(42)', 'OUT (42),A', 'IN B,(C)', 'IN A,(C)',
                'OUT (C),B', 'OUT (C),A', 'JP (HL)')
    for index in ('IX', 'IY'):
        yield f'LD {index},4660'
        yield f'LD {index},(4660)'
        yield f'LD (4660),{index}'
        yield f'LD SP,{index}'
        for op in ('INC', 'DEC', 'PUSH', 'POP', 'JP'):
            yield f'{op} ({index})' if op == 'JP' else f'{op} {index}'
        yield f'EX (SP),{index}'
        for pair in ('BC', 'DE', index, 'SP'):
            yield f'ADD {index},{pair}'
        for displacement in (-128, -1, 0, 1, 127):
            mem = f'({index}{displacement:+d})'
            for reg in ('B', 'C', 'D', 'E', 'H', 'L', 'A'):
                yield f'LD {reg},{mem}'
                yield f'LD {mem},{reg}'
            yield f'LD {mem},165'
            yield f'INC {mem}'
            yield f'DEC {mem}'
            for op in ('ADD A,', 'ADC A,', 'SUB ', 'SBC A,', 'AND ', 'XOR ', 'OR ', 'CP '):
                yield op + mem
            for op in ('RLC', 'RRC', 'RL', 'RR', 'SLA', 'SRA', 'SRL'):
                yield f'{op} {mem}'
            for bit in range(8):
                for op in ('BIT', 'RES', 'SET'):
                    yield f'{op} {bit},{mem}'
    for op in ('JP', 'CALL', 'RET'):
        for cond in ('NZ', 'Z', 'NC', 'C', 'PO', 'PE', 'P', 'M'):
            yield f'{op} {cond}' if op == 'RET' else f'{op} {cond},4660'
    for vector in range(0, 64, 8):
        yield f'RST {vector}'
    for mode in range(3):
        yield f'IM {mode}'
    for op in ('ADD A,', 'ADC A,', 'SUB ', 'SBC A,', 'AND ', 'XOR ', 'OR ', 'CP '):
        yield op + '165'


def reference_bytes(reference, sources, pyz80=False):
    with tempfile.TemporaryDirectory() as directory:
        root = pathlib.Path(directory)
        source, output = root / 'test.asm', root / 'test.bin'
        lines = [line for source in sources for line in source.splitlines()]
        prefix = '' if pyz80 else '        CSEG' + chr(10)
        suffix = '' if pyz80 else '        END' + chr(10)
        source.write_text(prefix + '        ORG 0' + chr(10)
                          + ''.join(('' if ':' in line else '        ') + line + chr(10) for line in lines)
                          + suffix, encoding='ascii')
        command = ([sys.executable, str(reference), '--obj=' + str(output), str(source)] if pyz80 else
                   [sys.executable, str(reference), '-s', 'ZASM', '-t', 'Z80', '-b', str(output), str(source)])
        result = subprocess.run(command, capture_output=True, text=True)
        if result.returncode or (not pyz80 and '0 error(s)' not in result.stdout) or not output.exists():
            raise RuntimeError(result.stdout + result.stderr)
        return output.read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('reference', type=pathlib.Path, help='path to reference assembler Python script')
    parser.add_argument('--pyz80', action='store_true', help='use pyz80 instead of Z80Asm')
    args = parser.parse_args()
    samples = list(cases())
    differences = errors = matches = known_reference_errors = 0

    def compare(batch):
        nonlocal differences, errors, matches, known_reference_errors
        try:
            actual = [z80.assemble(line)[0] for line in batch]
            expected = reference_bytes(args.reference.resolve(), batch, args.pyz80)
            if b''.join(actual) == expected:
                matches += len(batch)
                return
        except Exception as error:
            if len(batch) == 1:
                errors += 1
                print(f'ERROR {batch[0]}: {error}')
                return
        if len(batch) > 1:
            mid = len(batch) // 2
            compare(batch[:mid])
            compare(batch[mid:])
        else:
            if not args.pyz80 and batch == ['RETN'] and actual[0] == bytes.fromhex('ED 45') and expected == bytes.fromhex('ED 34 35'):
                # Z80Asm revision 9fca2c4 uses b'\\xED45' for RETN.
                known_reference_errors += 1
                print('REFERENCE BUG RETN: Z80Asm emits ED 34 35; Zilog specifies ED 45')
                return
            differences += 1
            print(f'DIFF {batch[0]}: ours={actual[0].hex()} reference={expected.hex()}')

    for start in range(0, len(samples), 64):
        compare(samples[start:start + 64])
    for op in ('JR', 'JR NZ,', 'JR Z,', 'JR NC,', 'JR C,', 'DJNZ'):
        separator = '' if op.endswith(',') else ' '
        compare([f'{op}{separator}target' + chr(10) + 'NOP' + chr(10) + 'target: NOP'])
        compare(['target: NOP' + chr(10) + f'{op}{separator}target'])
    print(f'matches={matches} differences={differences} errors={errors} known_reference_errors={known_reference_errors}')
    return int(bool(differences or errors))


if __name__ == '__main__':
    sys.exit(main())
