#!/usr/bin/env python3
"""Compare MC68000 encodings with ClownAssembler in WSL.

Usage: python tools/asm/tests/m68000/compare_m68000_clown.py /path/to/clownassembler
The executable path is in WSL. Requires Windows with WSL.
"""
import argparse
import pathlib
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_68000 import assembler as m68000
from compare_m68000 import cases


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('assembler', help='ClownAssembler executable path in WSL')
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(dir=pathlib.Path(__file__).resolve().parent) as tmp:
        folder = pathlib.Path(tmp)
        linux = f'/mnt/{folder.drive[0].lower()}/' + '/'.join(folder.parts[1:])
        entries, lines = [], []
        for i, source in enumerate(dict.fromkeys(cases())):
            data = m68000.assemble(source)[0]
            entries.append((source, data))
            for line in source.replace('target', f'target{i}').splitlines():
                lines.append(line if ':' in line else '        ' + line)
        (folder / 'test.asm').write_text('\n'.join(lines) + '\n', encoding='utf-8')
        result = subprocess.run(['wsl', args.assembler, '-c', '-i', linux + '/test.asm',
                                 '-o', linux + '/test.bin'], capture_output=True, text=True)
        if result.returncode:
            print(result.stderr)
            return 1
        reference = (folder / 'test.bin').read_bytes()
        offset = matches = failures = 0
        for source, data in entries:
            actual = reference[offset:offset + len(data)]
            offset += len(data)
            if actual != data:
                failures += 1
                print(f'FAIL {source!r}: {data.hex()} != {actual.hex()}')
            else:
                matches += 1
        if offset != len(reference):
            failures += 1
            print(f'Length mismatch: {offset} != {len(reference)}')
        print(f'ClownAssembler: {matches} matches, {failures} failures')
        return bool(failures)


if __name__ == '__main__':
    raise SystemExit(main())
