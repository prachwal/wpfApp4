#!/usr/bin/env python3
"""Compare SM83 encodings with RGBDS rgbasm and rgblink."""
import argparse
import pathlib
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_sm83 import assembler as sm83


def cases():
    yield from 'NOP HALT STOP DI EI RLCA RRCA RLA RRA DAA CPL SCF CCF RETI RET'.split()
    regs = ('B', 'C', 'D', 'E', 'H', 'L', '[HL]', 'A')
    for dst in regs:
        for src in regs:
            if dst != '[HL]' or src != '[HL]':
                yield f'LD {dst},{src}'
        yield f'LD {dst},165'
        yield f'INC {dst}'
        yield f'DEC {dst}'
        for op in ('ADD A,', 'ADC A,', 'SUB ', 'SBC A,', 'AND ', 'XOR ', 'OR ', 'CP '):
            yield op + dst
        for op in ('RLC', 'RRC', 'RL', 'RR', 'SLA', 'SRA', 'SWAP', 'SRL'):
            yield f'{op} {dst}'
        for bit in range(8):
            for op in ('BIT', 'RES', 'SET'):
                yield f'{op} {bit},{dst}'
    for pair in ('BC', 'DE', 'HL', 'SP'):
        yield f'LD {pair},4660'
        yield f'INC {pair}'
        yield f'DEC {pair}'
        yield f'ADD HL,{pair}'
    for pair in ('BC', 'DE', 'HL', 'AF'):
        yield f'PUSH {pair}'
        yield f'POP {pair}'
    yield from ('LD [BC],A', 'LD A,[BC]', 'LD [DE],A', 'LD A,[DE]',
                'LD [HL+],A', 'LD A,[HL+]', 'LD [HL-],A', 'LD A,[HL-]',
                'LD [4660],A', 'LD A,[4660]', 'LD [4660],SP', 'LD SP,HL',
                'LDH [65408],A', 'LDH A,[65535]', 'LDH [C],A', 'LDH A,[C]', 'JP HL')
    for value in (0, 1, 127, 128, 255):
        yield f'LD A,{value}'
        for op in ('ADD A,', 'ADC A,', 'SUB ', 'SBC A,', 'AND ', 'XOR ', 'OR ', 'CP '):
            yield op + str(value)
    for value in (-128, -1, 0, 1, 127):
        yield f'ADD SP,{value}'
        yield f'LD HL,SP{value:+d}'
    for value in range(0, 64, 8):
        yield f'RST {value}'
    for op in ('JP', 'CALL', 'RET', 'JR'):
        for cond in ('NZ', 'Z', 'NC', 'C'):
            if op == 'RET':
                yield f'RET {cond}'
            elif op != 'JR':
                yield f'{op} {cond},4660'
            else:
                yield f'JR {cond},target' + chr(10) + 'target: NOP'
    yield 'JP 4660'
    yield 'CALL 4660'
    yield 'JR target' + chr(10) + 'NOP' + chr(10) + 'target: HALT'
    yield 'target: NOP' + chr(10) + 'JR target'
    yield 'JR target' + chr(10) + 'DS 127' + chr(10) + 'target: NOP'
    yield 'target: NOP' + chr(10) + 'DS 125' + chr(10) + 'JR target'


def reference_bytes(directory, sources):
    with tempfile.TemporaryDirectory() as temp:
        root = pathlib.Path(temp)
        source, obj, rom = root / 'test.asm', root / 'test.o', root / 'test.gb'
        source.write_text('SECTION "test", ROM0[$0000]' + chr(10)
                          + chr(10).join(sources) + chr(10), encoding='ascii')
        for command in ([str(directory / 'rgbasm.exe'), '-o', str(obj), str(source)],
                        [str(directory / 'rgblink.exe'), '-x', '-o', str(rom), str(obj)]):
            result = subprocess.run(command, capture_output=True, text=True)
            if result.returncode:
                raise RuntimeError(result.stdout + result.stderr)
        return rom.read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=pathlib.Path, help='directory containing RGBDS executables')
    args = parser.parse_args()
    directory = args.directory.resolve()
    samples = list(cases())
    matches = differences = errors = 0

    def compare(batch):
        nonlocal matches, differences, errors
        try:
            actual = [sm83.assemble(line)[0] for line in batch]
            expected = reference_bytes(directory, batch)
            if b''.join(actual) == expected:
                matches += len(batch)
                return
        except Exception as error:
            if len(batch) == 1:
                errors += 1
                print(f'ERROR {batch[0]}: {error}')
                return
        if len(batch) > 1:
            middle = len(batch) // 2
            compare(batch[:middle])
            compare(batch[middle:])
        else:
            differences += 1
            print(f'DIFF {batch[0]}: ours={actual[0].hex()} reference={expected.hex()}')

    # Branch samples contain local labels, so assemble them individually.
    plain = [sample for sample in samples if 'target' not in sample]
    branches = [sample for sample in samples if 'target' in sample]
    for start in range(0, len(plain), 64):
        compare(plain[start:start + 64])
    for sample in branches:
        compare([sample])
    print(f'matches={matches} differences={differences} errors={errors}')
    return int(bool(differences or errors))


if __name__ == '__main__':
    sys.exit(main())
