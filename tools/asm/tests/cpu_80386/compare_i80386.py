#!/usr/bin/env python3
"""Compare 80386 encodings with NASM in 16- and 32-bit modes."""
import argparse
import pathlib
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_80386 import assembler as i80386


def cases():
    yield from ('NOP HLT CLI STI CLC STC CMC CLD STD LAHF SAHF CBW CWD '
                'CWDE CDQ PUSHF POPF PUSHFD POPFD PUSHA POPA PUSHAD POPAD '
                'MOVSB MOVSW MOVSD CMPSB CMPSW CMPSD STOSB STOSW STOSD '
                'LODSB LODSW LODSD SCASB SCASW SCASD IRET IRETD '
                'INSB INSW OUTSB OUTSW INSD OUTSD CLTS').split()
    yield from ('REP MOVSD', 'REP MOVSW', 'REPNE SCASB', 'LOCK ADD DWORD [EBX],1')
    r8 = ('AL', 'CL', 'DL', 'BL', 'AH', 'CH', 'DH', 'BH')
    for dst in r8:
        for src in r8:
            for op in ('MOV', 'XCHG', 'ADD', 'OR', 'ADC', 'SBB', 'AND', 'SUB', 'XOR', 'CMP', 'TEST'):
                yield f'{op} {dst},{src}'
        for value in (0, 1, 127, 128, 255):
            for op in ('MOV', 'ADD', 'SUB', 'CMP', 'TEST'):
                yield f'{op} {dst},{value}'
    r16 = ('AX', 'CX', 'DX', 'BX', 'SP', 'BP', 'SI', 'DI')
    r32 = ('EAX', 'ECX', 'EDX', 'EBX', 'ESP', 'EBP', 'ESI', 'EDI')
    for regs in (r16, r32):
        for dst in regs:
            for src in regs:
                yield f'MOV {dst},{src}'
                yield f'XCHG {dst},{src}'
                for op in ('ADD', 'OR', 'ADC', 'SBB', 'AND', 'SUB', 'XOR', 'CMP', 'TEST'):
                    yield f'{op} {dst},{src}'
            for op in ('INC', 'DEC', 'NOT', 'NEG', 'MUL', 'IMUL', 'DIV', 'IDIV'):
                yield f'{op} {dst}'
            for op in ('ROL', 'ROR', 'RCL', 'RCR', 'SHL', 'SHR', 'SAR'):
                for count in ('1', 'CL', '2', '31'):
                    yield f'{op} {dst},{count}'
            for value in (0, 1, 127, 128, 255, 32767, 65535):
                yield f'MOV {dst},{value}'
                for op in ('ADD', 'SUB', 'CMP', 'TEST'):
                    yield f'{op} {dst},{value}'
            yield f'PUSH {dst}'
            yield f'POP {dst}'
        for op in ('BSF', 'BSR', 'IMUL', 'LAR', 'LSL'):
            for dst in regs[:4]:
                for src in regs[:4]:
                    yield f'{op} {dst},{src}'
        for op in ('BT', 'BTS', 'BTR', 'BTC'):
            for dst in regs[:4]:
                for src in (regs[1], '0', '31'):
                    yield f'{op} {dst},{src}'
        for op in ('SHLD', 'SHRD'):
            for count in ('1', '31', 'CL'):
                yield f'{op} {regs[0]},{regs[3]},{count}'
        for value in (-129, -128, 0, 127, 128, 32767):
            yield f'IMUL {regs[0]},{regs[3]},{value}'
        for op in ('MOVZX', 'MOVSX'):
            yield f'{op} {regs[0]},BYTE [BX]'
    for ea in ('EAX', 'ESP', 'EBP', 'EBX+ESI', 'EAX+ECX*2',
               'EBX+EDX*4', 'EBP+EDI*8', 'ESP+ECX*4', 'ECX*4',
               'EAX+ESI*2+127', 'EBP+ECX*4-128', 'EBX+128', 'EAX-129',
               'BX+SI', 'BP+DI-128'):
        mem = f'[{ea}]'
        for reg in ('AL', 'AX', 'EAX', 'EDX'):
            yield f'MOV {reg},{mem}'
            yield f'MOV {mem},{reg}'
        yield f'LEA EAX,{mem}'
        yield f'LEA AX,{mem}'
    for ea in ('BX', 'BP', 'SI', 'DI', 'BX+SI', 'BX+DI', 'BP+SI', 'BP+DI'):
        for displacement in ('-129', '-128', '0', '127', '128', '32767'):
            yield f'MOV DX,[{ea}{displacement if displacement.startswith("-") else "+" + displacement}]'
    for ea in ('EAX', 'EBP', 'ESP', 'EBX+ECX*4'):
        for displacement in ('-129', '-128', '0', '127', '128', '12345678H'):
            yield f'MOV EDX,[{ea}{displacement if displacement.startswith("-") else "+" + displacement}]'
    for value in ('-2147483648', '-129', '65536', '12345678H', '0FFFFFFFFH'):
        yield f'MOV EAX,{value}'
        yield f'ADD EDX,{value}'
        yield f'IMUL EAX,EBX,{value}'
    yield from ('CALL FAR 1234H:5678H', 'JMP FAR 1234H:5678H',
                'CALL [EBX]', 'JMP [EBX]', 'CALL FAR [EBX]', 'JMP FAR [EBX]')
    for seg in ('ES', 'CS', 'SS', 'DS', 'FS', 'GS'):
        yield f'MOV AX,{seg}'
        yield f'MOV EAX,{seg}'
        yield f'PUSH {seg}'
        if seg != 'CS':
            yield f'MOV {seg},AX'
            yield f'POP {seg}'
        yield f'MOV EAX,{seg}:[EBX]'
    for reg in ('CR0', 'CR2', 'CR3', 'DR0', 'DR1', 'DR2', 'DR3', 'DR6', 'DR7', 'TR6', 'TR7'):
        yield f'MOV EAX,{reg}'
        yield f'MOV {reg},EAX'
    for op in ('LFS', 'LGS', 'LSS'):
        yield f'{op} EAX,[EBX+ECX*4+8]'
        yield f'{op} AX,[BX]'
    for op in ('SETO', 'SETNO', 'SETB', 'SETAE', 'SETE', 'SETNE', 'SETBE', 'SETA',
               'SETS', 'SETNS', 'SETP', 'SETNP', 'SETL', 'SETGE', 'SETLE', 'SETG'):
        yield f'{op} AL'
        yield f'{op} BYTE [EAX+4]'
    for op in ('SGDT', 'SIDT', 'LGDT', 'LIDT'):
        yield f'{op} [EBX+ECX*4+8]'
    for op in ('SLDT', 'STR', 'LLDT', 'LTR', 'SMSW', 'LMSW', 'VERR', 'VERW'):
        yield f'{op} AX'
        yield f'{op} WORD [EBX]'
    for op in ('SLDT', 'STR', 'SMSW'):
        yield f'{op} EAX'
    for op in ('LAR', 'LSL'):
        yield f'{op} EAX,AX'
        yield f'{op} EAX,WORD [EBX]'
        yield f'{op} AX,EAX'
    yield from ('PUSHAW', 'POPAW', 'PUSHAD', 'POPAD', 'PUSH 128', 'PUSH -1',
                'ENTER 1234,3', 'LEAVE', 'BOUND AX,[BX]', 'ARPL AX,BX',
                'MOV AX,[4660]', 'MOV EAX,[4660]', 'MOV [4660],EAX')
    for op in ('JZ', 'JNZ', 'JG', 'JL', 'JC'):
        yield f'{op} SHORT target' + chr(10) + 'target: NOP'
        yield f'{op} NEAR target' + chr(10) + 'target: NOP'
    for op in ('JMP SHORT', 'JMP NEAR', 'CALL', 'LOOP', 'JCXZ', 'JECXZ'):
        yield f'{op} target' + chr(10) + 'target: NOP'


def reference_bytes(nasm, sources, bits, cpu=386):
    with tempfile.TemporaryDirectory() as temp:
        root = pathlib.Path(temp)
        source, output = root / 'test.asm', root / 'test.bin'
        lines = [f'BITS {bits}', f'CPU {cpu}']
        for i, sample in enumerate(sources):
            lines.extend((f'__case_{i}:', sample))
        lines.extend(('__case_end:', 'dd ' + ','.join(
            [f'__case_{i}' for i in range(len(sources))] + ['__case_end'])))
        source.write_text(chr(10).join(lines) + chr(10), encoding='ascii')
        result = subprocess.run([str(nasm), '-f', 'bin', '-o', str(output), str(source)],
                                capture_output=True, text=True)
        if result.returncode:
            raise RuntimeError(result.stdout + result.stderr)
        binary = output.read_bytes()
        table_size = 4 * (len(sources) + 1)
        offsets = struct.unpack('<' + 'I' * (len(sources) + 1), binary[-table_size:])
        return [binary[a:b] for a, b in zip(offsets, offsets[1:])]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('nasm', type=pathlib.Path, help='path to NASM executable')
    parser.add_argument('--bits', type=int, choices=(16, 32), help='compare one mode only')
    parser.add_argument('--verbose', action='store_true', help='show all differences')
    args = parser.parse_args()
    samples = list(cases())
    matches = differences = errors = 0

    def compare(batch, bits):
        nonlocal matches, differences, errors
        try:
            actual = [i80386.assemble(line, bits=bits)[0] for line in batch]
            expected = reference_bytes(args.nasm.resolve(), batch, bits)
            for sample, ours, reference in zip(batch, actual, expected):
                if ours == reference:
                    matches += 1
                else:
                    differences += 1
                    if args.verbose or differences <= 20:
                        print(f'DIFF bits={bits} {sample}: ours={ours.hex()} reference={reference.hex()}')
            return
        except Exception as error:
            if len(batch) == 1:
                errors += 1
                if errors <= 20:
                    print(f'ERROR bits={bits} {batch[0]}: {error}')
                return
        if len(batch) > 1:
            middle = len(batch) // 2
            compare(batch[:middle], bits)
            compare(batch[middle:], bits)

    plain = [sample for sample in samples if 'target' not in sample]
    branches = [sample for sample in samples if 'target' in sample]
    for bits in ((args.bits,) if args.bits else (16, 32)):
        for start in range(0, len(plain), 64):
            compare(plain[start:start + 64], bits)
        for sample in branches:
            compare([sample], bits)
    print(f'matches={matches} differences={differences} errors={errors}')
    return int(bool(differences or errors))


if __name__ == '__main__':
    sys.exit(main())
