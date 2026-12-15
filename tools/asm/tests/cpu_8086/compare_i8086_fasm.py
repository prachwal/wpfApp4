#!/usr/bin/env python3
"""Compare Intel 8086 output with the independent Flat Assembler."""
import argparse
import pathlib
import re
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_8086 import assembler as i8086
from compare_i8086 import cases


def fasm_source(source):
    source = (source.replace('JMP FAR [', 'JMP DWORD [')
              .replace('CALL FAR [', 'CALL DWORD ['))
    if source.startswith('IMUL ') and ',target' in source:
        # Match the local assembler's fixed 16-bit forward immediate.
        source = source.replace(',target', ',WORD target')
    segment = re.search(r'\b(ES|CS|SS|DS):\[([^\]]+)\]', source)
    if segment:
        # An explicit prefix preserves even a redundant default segment.
        source = segment[1] + ' ' + source[:segment.start()] + '[' + segment[2] + ']' + source[segment.end():]
    return 'XLATB' if source == 'XLAT' else source


def reference_bytes(fasm, sources):
    with tempfile.TemporaryDirectory() as temp:
        root = pathlib.Path(temp)
        source, output = root / 'test.asm', root / 'test.bin'
        source.write_text('format binary' + chr(10) + 'use16' + chr(10)
                          + chr(10).join(map(fasm_source, sources)) + chr(10), encoding='ascii')
        result = subprocess.run([str(fasm), str(source), str(output)], capture_output=True, text=True)
        if result.returncode or not output.exists():
            raise RuntimeError(result.stdout + result.stderr)
        return output.read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('fasm', type=pathlib.Path, help='path to fasm executable')
    args = parser.parse_args()
    samples = list(cases())
    matches = differences = errors = 0

    def compare(batch):
        nonlocal matches, differences, errors
        try:
            actual = [i8086.assemble(line)[0] for line in batch]
            expected = reference_bytes(args.fasm.resolve(), batch)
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
            if differences <= 20:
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
