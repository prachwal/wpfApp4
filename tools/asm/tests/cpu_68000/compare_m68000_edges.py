#!/usr/bin/env python3
"""Compare MC68000 boundary cases against ClownAssembler or GNU as in WSL."""
import argparse
import pathlib
import re
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
from assemblers.cpu_68000 import assembler as m68000


def equivalent(source, actual, expected):
    # The upper byte of a byte-sized immediate extension is ignored by the CPU.
    # GNU as sign-extends negative literals and ClownAssembler clears it.
    return (re.fullmatch(r'MOVE\.B #-[0-9]+,D[0-7]', source) is not None
            and len(actual) == len(expected) == 4
            and actual[:2] == expected[:2] and actual[2] in (0, 255)
            and expected[2] in (0, 255) and actual[3] == expected[3])


def cases():
    for n in (-128, -127, -1, 0, 1, 126, 127):
        yield f'MOVEQ #{n},D7'
        yield f'MOVE.B #{n},D3'
        yield f'MOVE.W {n}(A7,D7.L),D6'
        yield f'MOVE.L {n}(A0,A0.W),D0'
    yield 'MOVE.B #255,D3'
    for n in (-32768, -32767, -129, -128, -1, 1, 127, 128, 32766, 32767):
        yield f'MOVE.W {n}(A0),D0'
        yield f'LINK A7,#{n}'
        yield f'ADDI.W #{n},D0'
    for n in (0, 1, 32767, 0xFFFF8000, 0xFFFFFFFF):
        yield f'MOVE.W ${n:04X}.W,D0'
    for n in (0x10000, 0x10001, 0x7FFFFFFF, 0x80000000, 0xFFFFFF7F):
        yield f'MOVE.L #${n:08X},D0'
    for n in range(1, 9):
        yield f'ADDQ.L #{n},A7'
        yield f'ASL.L #{n},D7'
    for n in (0, 15, 31, 32, 127, 255):
        yield f'BSET #{n},D7'
        yield f'BTST #{n},(A7)'
    for n in (-128, -127, -2, 1, 126, 127):
        # The target label follows the instruction, so its address is known.
        yield f'BRA.S target{n:+d}\ntarget: NOP'
    for n in (-129, -1, 0, 1, 128, 32765):
        yield f'BRA.W target{n:+d}\ntarget: NOP'
        yield f'DBRA D7,target{n:+d}\ntarget: NOP'
    for n in (-130, -129, -1, 1, 124, 125):
        yield f'MOVE.W target{n:+d}(PC,D7.L),D0\ntarget: NOP'
    for n in (-32768, -1, 0, 1, 32765):
        yield f'MOVE.L target{n:+d}(PC),D0\ntarget: NOP'
    for instruction in ('BRA.S target', 'BRA.W target', 'DBRA D0,target',
                        'MOVE.W target(PC),D0', 'MOVEM.W target(PC),D0-D1'):
        yield f'target: NOP\n{instruction}'
    for registers in ('D0', 'D7', 'A0', 'A7', 'D0-D7/A0-A7', 'D0/D7/A0/A7'):
        yield f'MOVEM.W {registers},-(A7)'
        yield f'MOVEM.L (A7)+,{registers}'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--clown', help='ClownAssembler executable path in WSL')
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(dir=pathlib.Path(__file__).resolve().parent) as tmp:
        folder = pathlib.Path(tmp)
        linux = f'/mnt/{folder.drive[0].lower()}/' + '/'.join(folder.parts[1:])
        entries, lines = [], [] if args.clown else ['.text']
        for i, source in enumerate(dict.fromkeys(cases())):
            try:
                data = m68000.assemble(source)[0]
            except m68000.AsmError as ex:
                print(f'Invalid test case {source!r}: {ex}')
                return 1
            entries.append((source, data))
            for line in source.replace('target', f'target{i}').splitlines():
                if not args.clown:
                    line = line.replace('$', '0x')
                lines.append(line if ':' in line else '        ' + line)
        (folder / 'test.asm').write_text('\n'.join(lines) + '\n', encoding='utf-8')
        commands = ([['wsl', args.clown, '-c', '-i', linux + '/test.asm', '-o', linux + '/test.bin']]
                    if args.clown else [
                        ['wsl', 'm68k-linux-gnu-as', '-m68000', '--register-prefix-optional',
                         '-o', linux + '/test.o', linux + '/test.asm'],
                        ['wsl', 'm68k-linux-gnu-objcopy', '-O', 'binary', '-j', '.text',
                         linux + '/test.o', linux + '/test.bin']])
        for command in commands:
            result = subprocess.run(command, capture_output=True, text=True)
            if result.returncode:
                print(result.stderr)
                return 1
        reference = (folder / 'test.bin').read_bytes()
        offset = matches = equivalent_count = failures = 0
        for source, data in entries:
            actual = reference[offset:offset + len(data)]
            offset += len(data)
            if data == actual:
                matches += 1
            elif equivalent(source, data, actual):
                equivalent_count += 1
                print(f'EQUIVALENT {source!r}: {data.hex()} / {actual.hex()}')
            else:
                failures += 1
                print(f'FAIL {source!r}: {data.hex()} != {actual.hex()}')
        if offset != len(reference):
            failures += 1
            print(f'Length mismatch: {offset} != {len(reference)}')
        print(f'Edge cases: {matches} exact, {equivalent_count} equivalent, {failures} failures')
        return bool(failures)


if __name__ == '__main__':
    raise SystemExit(main())
