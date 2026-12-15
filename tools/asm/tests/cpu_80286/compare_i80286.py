#!/usr/bin/env python3
"""Compare 80286 encodings with NASM or Flat Assembler."""
import argparse
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / 'cpu_8086'))
from assemblers.cpu_80286 import assembler as i80286
from compare_i8086 import cases as base_cases, reference_bytes as nasm_bytes
from compare_i8086_fasm import reference_bytes as fasm_bytes


def cases():
    yield from base_cases()
    yield from 'PUSHA POPA LEAVE INSB INSW OUTSB OUTSW'.split()
    yield from ('REP INSB', 'REP INSW', 'REP OUTSB', 'REP OUTSW')
    for allocation in (0, 1, 128, 65535):
        for nesting in (0, 1, 31, 255):
            yield f'ENTER {allocation},{nesting}'
    for value in (-32768, -129, -128, -1, 0, 1, 127, 128, 32767, 65408, 65535):
        yield f'PUSH {value}'
        for reg in ('AX', 'BX', 'DI'):
            yield f'IMUL {reg},BX,{value}'
            yield f'IMUL {reg},WORD [BP+SI+4],{value}'
    for reg in ('AL', 'AH', 'BL', 'AX', 'BX', 'BP', 'SI'):
        for op in ('ROL', 'ROR', 'RCL', 'RCR', 'SHL', 'SHR', 'SAR'):
            for value in (0, 2, 31, 255):
                yield f'{op} {reg},{value}'
    for reg in ('AX', 'BX', 'BP', 'SI', 'DI'):
        yield f'BOUND {reg},[BX+SI]'
        for src in ('AX', 'DX', 'WORD [BX]', 'WORD [BP+DI-128]'):
            yield f'LAR {reg},{src}'
            yield f'LSL {reg},{src}'
        yield f'ARPL {reg},DX'
        yield f'ARPL WORD [BX],{reg}'
    for op in ('SLDT', 'STR', 'LLDT', 'LTR', 'SMSW', 'LMSW', 'VERR', 'VERW'):
        for operand in ('AX', 'DI', 'WORD [BX]', 'WORD ES:[BP+4]'):
            yield f'{op} {operand}'
    for op in ('SGDT', 'SIDT', 'LGDT', 'LIDT'):
        for operand in ('[BX]', '[BP+DI-128]', 'ES:[4660]'):
            yield f'{op} {operand}'
    yield 'CLTS'
    yield 'PUSH WORD [BX]'
    yield 'IMUL AX,WORD [BX],target' + chr(10) + 'target: NOP'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('reference', type=pathlib.Path, help='path to reference executable')
    parser.add_argument('--fasm', action='store_true', help='use FASM in use16 mode')
    args = parser.parse_args()
    reference = args.reference.resolve()
    samples = list(cases())
    matches = differences = errors = 0

    def compare(batch):
        nonlocal matches, differences, errors
        try:
            actual = [i80286.assemble(line)[0] for line in batch]
            expected = (fasm_bytes(reference, batch) if args.fasm else
                        nasm_bytes(reference, batch, cpu='286'))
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
            if differences <= 30:
                print(f'DIFF {batch[0]}: ours={actual[0].hex()} reference={expected.hex()}')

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
