#!/usr/bin/env python3
"""Compare 8086 encodings with NASM in 16-bit CPU 8086 mode."""
import argparse
import pathlib
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_8086 import assembler as i8086


def cases():
    yield from ('NOP HLT CLI STI CLC STC CMC CLD STD LAHF SAHF PUSHF POPF '
                'CBW CWD DAA DAS AAA AAS XLAT MOVSB MOVSW CMPSB CMPSW '
                'LODSB LODSW STOSB STOSW SCASB SCASW IRET RET RETF').split()
    r8 = ('AL', 'CL', 'DL', 'BL', 'AH', 'CH', 'DH', 'BH')
    r16 = ('AX', 'CX', 'DX', 'BX', 'SP', 'BP', 'SI', 'DI')
    for regs in (r8, r16):
        for dst in regs:
            for src in regs:
                yield f'MOV {dst},{src}'
                yield f'XCHG {dst},{src}'
                for op in ('ADD', 'OR', 'ADC', 'SBB', 'AND', 'SUB', 'XOR', 'CMP', 'TEST'):
                    yield f'{op} {dst},{src}'
            for op in ('INC', 'DEC', 'NOT', 'NEG', 'MUL', 'IMUL', 'DIV', 'IDIV'):
                yield f'{op} {dst}'
            for op in ('ROL', 'ROR', 'RCL', 'RCR', 'SHL', 'SHR', 'SAR'):
                yield f'{op} {dst},1'
                yield f'{op} {dst},CL'
    for reg in r8 + r16:
        for value in (0, 1, 127, 128, 255):
            yield f'MOV {reg},{value}'
            for op in ('ADD', 'OR', 'ADC', 'SBB', 'AND', 'SUB', 'XOR', 'CMP', 'TEST'):
                yield f'{op} {reg},{value}'
    for reg in r16:
        yield f'PUSH {reg}'
        yield f'POP {reg}'
    for seg in ('ES', 'CS', 'SS', 'DS'):
        yield f'PUSH {seg}'
        if seg != 'CS':
            yield f'POP {seg}'
            yield f'MOV {seg},AX'
        yield f'MOV AX,{seg}'
    for ea in ('BX+SI', 'BX+DI', 'BP+SI', 'BP+DI', 'SI', 'DI', 'BP', 'BX'):
        for disp in (-129, -128, -1, 0, 1, 127, 128, 32767, 65408, 65535):
            mem = f'[{ea}{disp:+d}]'
            yield f'MOV AX,{mem}'
            yield f'MOV {mem},DX'
            yield f'MOV BYTE {mem},42'
            yield f'ADD WORD {mem},127'
            yield f'LEA SI,{mem}'
    yield from ('MOV AX,[4660]', 'MOV [4660],AL', 'MOV DX,[4660]',
                'MOV WORD [4660],1234', 'LDS SI,[BX]', 'LES DI,[BP]',
                'MOV AX,ES:[BX]', 'MOV DS:[SI],CL', 'IN AL,42', 'IN AX,DX',
                'OUT 42,AL', 'OUT DX,AX', 'INT 33', 'INT 3', 'RET 4', 'RETF 4',
                'AAM', 'AAD', 'REP MOVSB', 'REPNE SCASB', 'LOCK ADD WORD [BX],CX',
                'JMP AX', 'CALL AX', 'CALL WORD [BX]', 'JMP WORD [BX]',
                'PUSH WORD [BX]', 'POP WORD [BP]', 'TEST AX,[BX]',
                'JMP FAR [BX]', 'CALL FAR [BX]', 'JMP 4660:5678', 'CALL 4660:5678',
                'MOV AX,[-1+BX]', 'MOV DX,[SI+BX-128]',
                'JMP 4660', 'CALL 4660')
    for value in (256, 32767, 32768, 65407, 65408, 65535):
        for op in ('MOV', 'ADD', 'SUB', 'CMP', 'TEST'):
            yield f'{op} AX,{value}'
            yield f'{op} BX,{value}'
    for op in ('JZ', 'JNZ', 'JC', 'JNC', 'JO', 'JNO', 'JS', 'JNS', 'JP', 'JNP',
               'JA', 'JAE', 'JB', 'JBE', 'JG', 'JGE', 'JL', 'JLE', 'LOOP', 'LOOPE',
               'LOOPNE', 'JCXZ', 'JMP SHORT'):
        yield f'{op} target' + chr(10) + 'NOP' + chr(10) + 'target: NOP'
        yield 'target: NOP' + chr(10) + f'{op} target'
    yield 'CALL target' + chr(10) + 'target: RET'
    yield 'JMP NEAR target' + chr(10) + 'target: HLT'
    yield 'MOV AX,[target]' + chr(10) + 'target: DW 1234H'


def reference_bytes(nasm, sources, cpu='8086'):
    with tempfile.TemporaryDirectory() as temp:
        root = pathlib.Path(temp)
        source, output = root / 'test.asm', root / 'test.bin'
        source.write_text('BITS 16' + chr(10) + 'CPU ' + cpu + chr(10)
                          + chr(10).join(sources) + chr(10), encoding='ascii')
        result = subprocess.run([str(nasm), '-f', 'bin', '-o', str(output), str(source)],
                                capture_output=True, text=True)
        if result.returncode:
            raise RuntimeError(result.stdout + result.stderr)
        return output.read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('nasm', type=pathlib.Path, help='path to nasm executable')
    args = parser.parse_args()
    samples = list(cases())
    matches = differences = errors = 0

    def compare(batch):
        nonlocal matches, differences, errors
        try:
            actual = [i8086.assemble(line)[0] for line in batch]
            expected = reference_bytes(args.nasm.resolve(), batch)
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
