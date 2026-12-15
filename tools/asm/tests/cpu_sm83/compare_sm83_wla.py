#!/usr/bin/env python3
"""Compare SM83 encodings with WLA-DX wla-gb and wlalink."""
import argparse
import pathlib
import re
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_sm83 import assembler as sm83
from compare_sm83 import cases


def wla_source(source):
    lines = []
    for line in source.splitlines():
        if line == 'STOP':
            line = 'STOP 0'  # WLA's bare STOP emits only the first byte.
        if line.startswith('DS '):
            line = '.DSB ' + line[3:] + ',0'
        if line.startswith('LDH '):
            line = re.sub(r'\[(\d+)\]', lambda m: '[' + str(int(m[1]) & 255) + ']', line)
        line = line.replace('[', '(').replace(']', ')')
        lines.append(line)
    return chr(10).join(lines)


def reference_bytes(directory, sources):
    with tempfile.TemporaryDirectory() as temp:
        root = pathlib.Path(temp)
        newline = chr(10)
        header = newline.join(('.MEMORYMAP', 'SLOTSIZE $8000', 'DEFAULTSLOT 0',
                               'SLOT 0 START $0000', '.ENDME', '.ROMBANKSIZE $8000',
                               '.ROMBANKS 1', '.BANK 0 SLOT 0', '.ORG 0', ''))
        (root / 'test.asm').write_text(header + newline.join(map(wla_source, sources)) + newline,
                                       encoding='ascii')
        (root / 'linkfile').write_text('[objects]' + newline + 'test.o' + newline, encoding='ascii')
        for command in ([str(directory / 'wla-gb.exe'), '-o', 'test.o', 'test.asm'],
                        [str(directory / 'wlalink.exe'), '-b', 'linkfile', 'test.bin']):
            result = subprocess.run(command, cwd=root, capture_output=True, text=True)
            if result.returncode:
                raise RuntimeError(result.stdout + result.stderr)
        return (root / 'test.bin').read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=pathlib.Path, help='directory containing WLA-DX executables')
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
            mid = len(batch) // 2
            compare(batch[:mid])
            compare(batch[mid:])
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
