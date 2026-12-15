#!/usr/bin/env python3
"""Compare 6809 encodings with CoCoAssembler, Spasm or asm6809.

Usage: python tools/asm/tests/compare_m6809.py PATH_TO_COCOASSEMBLER
       python tools/asm/tests/compare_m6809.py PATH_TO_SPASM --spasm
       python tools/asm/tests/compare_m6809.py PATH_TO_ASM6809_EXE --asm6809
"""
import argparse
import contextlib
import io
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_6809 import assembler as m6809


def cases():
    inherent = 'NOP SYNC DAA SEX RTS ABX RTI MUL SWI SWI2 SWI3 NEGA COMB ASLA RORB CLRA'
    yield from inherent.split()
    for mnemonic in ('LDA', 'LDB', 'LDD', 'LDX', 'LDY', 'LDU', 'LDS',
                     'SUBD', 'ADDD', 'CMPX', 'CMPY', 'CMPU', 'CMPS'):
        for operand in ('#$42', '<$42', '$1234', ',X'):
            yield f'{mnemonic} {operand}'
    for mnemonic in ('STA', 'STB', 'STD', 'STX', 'STY', 'STU', 'STS', 'JSR', 'JMP'):
        for operand in ('<$42', '$1234', ',X'):
            yield f'{mnemonic} {operand}'
    for operand in (',X', ',X+', ',X++', ',-Y', ',--U', 'A,S', 'B,X', 'D,Y',
                    '15,X', '-16,X', '16,X', '-129,X', '[,X]', '[5,X]', '[$1234]'):
        yield f'LDA {operand}'
    yield from ('TFR X,Y', 'TFR A,B', 'EXG D,X', 'PSHS A,B,PC', 'PULU S,DP,CC',
                'PSHU S', 'PULS U', 'PSHS U', 'PULU D',
                'BRA target\nNOP\ntarget: NOP', 'LBNE target\nNOP\ntarget: NOP',
                'target: NOP\nBNE target', 'target: NOP\nLBNE target')
    for mnemonic, modes in m6809.MEMORY.items():
        for mode, operand in (('immediate', '#$42'), ('direct', '<$42'),
                              ('indexed', ',X'), ('extended', '$1234')):
            if mode in modes:
                yield f'{mnemonic} {operand}'
    yield from m6809.INHERENT
    for mnemonic in m6809.RELATIVE:
        yield f'{mnemonic} target' + chr(10) + 'NOP' + chr(10) + 'target: NOP'
        yield 'target: NOP' + chr(10) + f'{mnemonic} target'
    for mnemonic in ('PSHS', 'PULS', 'PSHU', 'PULU'):
        other = 'U' if mnemonic.endswith('S') else 'S'
        for register in ('CC', 'A', 'B', 'D', 'DP', 'X', 'Y', other, 'PC'):
            yield f'{mnemonic} {register}'
    for operand in ('0,X', '-17,X', '-128,X', '-129,X', '127,X', '128,X',
                    '-32768,X', '32767,X', '<0,X', '>0,X', '[-128,Y]',
                    '[128,U]', '[,--S]', '[,S++]'):
        yield f'LDA {operand}'
    yield from ('LDA #-1', 'LDA #-128', 'LDD #-1', 'LDA <255', 'LDA >255')
    for instruction in ('LDA <target,PCR', 'LDY >target,PCR', 'LDA [target,PCR]'):
        yield instruction + chr(10) + 'NOP' + chr(10) + 'target: NOP'
        yield 'target: NOP' + chr(10) + instruction


def reference_source(source, spasm=False):
    lines = []
    for line in source.splitlines():
        if spasm and line.startswith('CWAI '):
            line = 'CWAIT ' + line[5:]
        if ':' in line:
            label, instruction = line.split(':', 1)
            lines.append(f'{label:<12}{instruction.strip()}' + chr(10))
        else:
            lines.append('        ' + line + chr(10))
    return lines


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('reference', type=pathlib.Path)
    reference_type = parser.add_mutually_exclusive_group()
    reference_type.add_argument('--spasm', action='store_true', help='use Spasm instead of CoCoAssembler')
    reference_type.add_argument('--asm6809', action='store_true', help='use an asm6809 executable')
    args = parser.parse_args()
    sys.path.insert(0, str(args.reference.resolve()))
    if args.asm6809:
        import subprocess
        import tempfile
    elif args.spasm:
        import spasm
        import tempfile
    else:
        from cocoasm.program import Program

    matches = differences = errors = 0
    for source in dict.fromkeys(cases()):
        try:
            log = io.StringIO()
            with contextlib.redirect_stdout(log):
                if args.asm6809:
                    with tempfile.TemporaryDirectory() as directory:
                        path = pathlib.Path(directory)
                        source_path, output_path = path / 'test.asm', path / 'test.bin'
                        source_path.write_text('\n'.join(
                            ('        ' + line if ':' not in line else line)
                            for line in source.splitlines()) + '\n', encoding='utf-8')
                        result = subprocess.run([str(args.reference.resolve()), '--6809', '-B',
                                                 '-o', str(output_path), str(source_path)],
                                                capture_output=True, text=True)
                        if result.returncode or not output_path.exists():
                            raise ValueError(result.stderr.strip() or result.stdout.strip())
                        reference = output_path.read_bytes()
                elif args.spasm:
                    with tempfile.TemporaryDirectory() as directory:
                        path = pathlib.Path(directory) / 'test.asm'
                        path.write_text(''.join(reference_source(source, spasm=True)), encoding='utf-8')
                        spasm.app_state = spasm.AppState()
                        spasm.app_state.verbose = False
                        spasm.assemble_file(str(path))
                        reference = b''.join(bytes(chunk['code']) for chunk in spasm.app_state.code)
                else:
                    program = Program()
                    program.process(reference_source(source))
                    reference = bytes(program.get_binary_array())
            actual = m6809.assemble(source)[0]
            if args.spasm and 'Processing error' in log.getvalue():
                raise ValueError('reference rejected source')
        except Exception as ex:
            errors += 1
            print(f'ERROR {source!r}: {type(ex).__name__}: {ex}')
            continue
        if actual == reference and reference:
            matches += 1
        else:
            differences += 1
            print(f'DIFF {source!r}: ours={actual.hex(" ")} reference={reference.hex(" ")}')
    print(f'matches={matches} differences={differences} errors={errors}')
    return int(bool(differences or errors))


if __name__ == '__main__':
    sys.exit(main())
