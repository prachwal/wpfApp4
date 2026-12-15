#!/usr/bin/env python3
"""Compare Intel 80486 encodings with NASM in both operand-size modes."""
import argparse
import pathlib
import re
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / 'cpu_80386'))
from assemblers.cpu_80486 import assembler as i80486
from compare_i80386 import cases as cases386, reference_bytes


def cases():
    yield from cases386()
    yield from ('INVD', 'WBINVD')
    r8 = ('AL', 'CL', 'DL', 'BL', 'AH', 'CH', 'DH', 'BH')
    r16 = ('AX', 'CX', 'DX', 'BX', 'SP', 'BP', 'SI', 'DI')
    r32 = ('EAX', 'ECX', 'EDX', 'EBX', 'ESP', 'EBP', 'ESI', 'EDI')
    for reg in r32:
        yield f'BSWAP {reg}'
    for op in ('XADD', 'CMPXCHG'):
        for regs, size in ((r8, 'BYTE'), (r16, 'WORD'), (r32, 'DWORD')):
            for dst in regs:
                for src in regs:
                    yield f'{op} {dst},{src}'
            for src in regs:
                for address in ('BX+SI', 'BP-128', 'EAX', 'ESP', 'EBP+ECX*4+128', '1234H'):
                    yield f'{op} {size} [{address}],{src}'
        yield f'LOCK {op} DWORD [EBX+ECX*4+8],EAX'
    for address in ('BX+SI', 'BP', '1234H', 'EAX', 'ESP', 'EBP+ECX*4+128', 'EAX+12345678H'):
        yield f'INVLPG [{address}]'
    yield 'INVLPG FS:[EBX]'
    for op in ('ADD', 'ADC', 'AND', 'OR', 'SBB', 'SUB', 'XOR', 'XCHG', 'XADD', 'CMPXCHG'):
        yield f'LOCK {op} DWORD [EBX],EAX'
        yield f'LOCK {op} DWORD FS:[EBX+ECX*4+8],EAX'
    for op in ('INC', 'DEC', 'NEG', 'NOT'):
        yield f'LOCK {op} WORD [EBX]'
    for op in ('BTC', 'BTR', 'BTS'):
        yield f'LOCK {op} DWORD [EBX],3'
    yield 'LOCK XCHG EAX,[EBX]'
    for base in ('EAX', 'ECX', 'EDX', 'EBX', 'ESP', 'EBP', 'ESI', 'EDI'):
        for index in ('EAX', 'ECX', 'EDX', 'EBX', 'EBP', 'ESI', 'EDI'):
            for scale in (2, 4, 8):
                for displacement in ('', '+127', '+128', '-128', '-129'):
                    yield f'XADD DWORD [{base}+{index}*{scale}{displacement}],EDX'
    for branch in ('JMP SHORT', 'JZ SHORT', 'LOOP'):
        for padding in (0, 127):
            yield chr(10).join((f'{branch} target', f'DS {padding}', 'target: NOP'))
        for padding in (0, 125):
            yield chr(10).join(('target: NOP', f'DS {padding}', f'{branch} target'))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('nasm', type=pathlib.Path, help='path to NASM executable')
    parser.add_argument('--bits', type=int, choices=(16, 32))
    parser.add_argument('--verbose', action='store_true')
    args = parser.parse_args()
    matches = differences = errors = 0

    def compare(batch, bits, cpu):
        nonlocal matches, differences, errors
        try:
            actual = [i80486.assemble(line, bits=bits)[0] for line in batch]
            reference = [re.sub(r'(?m)^DS (\d+)$', r'times \1 db 0', sample) for sample in batch]
            expected = reference_bytes(args.nasm.resolve(), reference, bits, cpu=cpu)
        except Exception as error:
            if len(batch) == 1:
                errors += 1
                if args.verbose or errors <= 20:
                    print(f'ERROR bits={bits} {batch[0]}: {error}')
                return
            middle = len(batch) // 2
            compare(batch[:middle], bits, cpu)
            compare(batch[middle:], bits, cpu)
            return
        for sample, ours, reference in zip(batch, actual, expected):
            if ours == reference:
                matches += 1
            else:
                differences += 1
                if args.verbose or differences <= 20:
                    print(f'DIFF bits={bits} {sample}: ours={ours.hex()} reference={reference.hex()}')

    samples = list(cases())
    plain = [sample for sample in samples if 'target' not in sample and 'CMPXCHG' not in sample]
    cmpxchg = [sample for sample in samples if 'CMPXCHG' in sample]
    branches = [sample for sample in samples if 'target' in sample]
    for bits in ((args.bits,) if args.bits else (16, 32)):
        for start in range(0, len(plain), 64):
            compare(plain[start:start + 64], bits, 486)
        # NASM marks the standard CMPXCHG opcode as PENT despite its use on the 486.
        for start in range(0, len(cmpxchg), 64):
            compare(cmpxchg[start:start + 64], bits, 586)
        for sample in branches:
            compare([sample], bits, 486)
    print(f'matches={matches} differences={differences} errors={errors}')
    return int(bool(differences or errors))


if __name__ == '__main__':
    sys.exit(main())
