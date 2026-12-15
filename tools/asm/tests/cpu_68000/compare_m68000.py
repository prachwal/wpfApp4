#!/usr/bin/env python3
"""Compare MC68000 output with GNU binutils in WSL.

Run on Windows with: python tools/asm/tests/m68000/compare_m68000.py
Requires m68k-linux-gnu-as and m68k-linux-gnu-objcopy in the default WSL distro.
"""
import pathlib
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
from assemblers.cpu_68000 import assembler as m68000


def cases():
    yield from m68000.FIXED
    yield from ('TRAP #15', 'STOP #$2700', 'LINK A6,#-32', 'UNLK A6', 'SWAP D7',
                'EXT.W D0', 'EXT.L D1', 'MOVEQ #-128,D7', 'MOVE.L A0,A7',
                'MOVE.W SR,D0', 'MOVE.W D0,SR', 'MOVE.W D0,CCR',
                'MOVE.L A0,USP', 'MOVE.L USP,A1', 'EXG D0,D7', 'EXG A0,A7',
                'EXG D2,A4', 'MOVEM.L D0-D3/A0-A2,-(A7)',
                'MOVEM.W (A7)+,D0-D3/A0-A2', 'MOVEP.W 4(A0),D1',
                'MOVEP.L D2,-8(A3)', 'CMPM.W (A0)+,(A1)+',
                'ABCD D0,D1', 'ABCD -(A0),-(A1)', 'SBCD D2,D3',
                'SBCD -(A2),-(A3)', 'NBCD (A0)', 'TAS D0',
                'ADD.L #$12345678,D0', 'ORI.B #$12,CCR', 'ANDI.W #$2700,SR')
    addresses = ('D2', '(A3)', '(A3)+', '-(A3)', '12(A3)', '-128(A3,D4.W)',
                 '127(A3,A4.L)', '$1234.W', '$123456.L', '#$12')
    for size in ('B', 'W', 'L'):
        for address in addresses:
            if size == 'L' and address.startswith('#'):
                address = '#$1234'  # GNU as otherwise substitutes MOVEQ.
            yield f'MOVE.{size} {address},D0'
            if not address.startswith('#'):
                yield f'MOVE.{size} D0,{address}'
        for name in ('CLR', 'NEG', 'NEGX', 'NOT', 'TST'):
            for address in ('D2', '(A3)', '12(A3)', '$123456.L'):
                yield f'{name}.{size} {address}'
        for name in ('ADD', 'SUB', 'CMP', 'AND', 'OR'):
            for address in ('D2', '(A3)', '12(A3)'):
                yield f'{name}.{size} {address},D0'
            if name != 'CMP':
                yield f'{name}.{size} D0,(A3)'
        for name in ('ADDI', 'SUBI', 'CMPI', 'ANDI', 'ORI', 'EORI'):
            yield f'{name}.{size} #$12,12(A3)'
        for name in ('ADDQ', 'SUBQ'):
            yield f'{name}.{size} #8,(A3)'
        for name in ('ADDX', 'SUBX'):
            yield f'{name}.{size} D0,D1'
            yield f'{name}.{size} -(A0),-(A1)'
        for name in ('ASL', 'ASR', 'LSL', 'LSR', 'ROL', 'ROR', 'ROXL', 'ROXR'):
            yield f'{name}.{size} #8,D2'
            yield f'{name}.{size} D1,D2'
    for name in ('JMP', 'JSR', 'PEA'):
        for address in ('(A0)', '12(A0)', '12(A0,D1.W)', '$123456.L'):
            yield f'{name} {address}'
    yield 'LEA 12(A0,D1.L),A2'
    for name in ('MULU', 'MULS', 'DIVU', 'DIVS', 'CHK'):
        yield f'{name}.W (A0),D2'
    for name in ('BTST', 'BCHG', 'BCLR', 'BSET'):
        yield f'{name} #3,(A0)'
        yield f'{name} D2,D0'
    for name in ('ASL', 'ASR', 'LSL', 'LSR', 'ROL', 'ROR', 'ROXL', 'ROXR'):
        yield f'{name}.W (A0)'
    for cond in ('RA', 'SR', 'HI', 'LS', 'CC', 'CS', 'NE', 'EQ', 'VC', 'VS',
                 'PL', 'MI', 'GE', 'LT', 'GT', 'LE'):
        yield f'B{cond}.S target\nNOP\ntarget: NOP'
        yield f'B{cond}.W target\nNOP\ntarget: NOP'
    for cond in m68000.COND:
        if cond in ('HS', 'LO'):
            continue
        yield f'DB{cond} D0,target\nNOP\ntarget: NOP'
        yield f'S{cond} (A0)'
    yield 'MOVE.W target(PC),D0\nNOP\ntarget: NOP'


def main():
    matches = failures = 0
    with tempfile.TemporaryDirectory(dir=pathlib.Path(__file__).resolve().parent) as tmp:
        folder = pathlib.Path(tmp)
        drive = folder.drive[0].lower()
        linux = f'/mnt/{drive}/' + '/'.join(folder.parts[1:])
        entries = []
        lines = ['.text']
        for i, source in enumerate(dict.fromkeys(cases())):
            try:
                ours = m68000.assemble(source)[0]
                gnu = source.replace('$', '0x').replace('target', f'target{i}')
                entries.append((source, ours))
                lines.extend(gnu.splitlines())
            except (ValueError, m68000.AsmError) as ex:
                failures += 1
                print(f'FAIL {source!r}: {ex}')
        (folder / 'test.s').write_text('\n'.join(lines) + '\n', encoding='utf-8')
        for command in (
            ['wsl', 'm68k-linux-gnu-as', '-m68000', '--register-prefix-optional',
             '-o', linux + '/test.o', linux + '/test.s'],
            ['wsl', 'm68k-linux-gnu-objcopy', '-O', 'binary', '-j', '.text',
             linux + '/test.o', linux + '/test.bin']):
            result = subprocess.run(command, capture_output=True, text=True)
            if result.returncode:
                print(result.stderr)
                return 1
        reference = (folder / 'test.bin').read_bytes()
        offset = 0
        for source, ours in entries:
            actual = reference[offset:offset + len(ours)]
            offset += len(ours)
            if ours != actual:
                failures += 1
                print(f'FAIL {source!r}: {ours.hex()} != {actual.hex()}')
            else:
                matches += 1
        if offset != len(reference):
            failures += 1
            print(f'Length mismatch: {offset} != {len(reference)}')
    print(f'GNU as: {matches} matches, {failures} failures')
    return bool(failures)


if __name__ == '__main__':
    raise SystemExit(main())
