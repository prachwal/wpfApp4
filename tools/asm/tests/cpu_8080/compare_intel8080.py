#!/usr/bin/env python3
"""Compare documented 8080 opcodes with a Suite8080 checkout."""
import argparse
import contextlib
import importlib.util
import io
import pathlib
import re
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_8080 import assembler as i8080
from assemblers.cpu_8085 import assembler as i8085
from test_intel8080 import vectors


def edge_cases():
    for value in (0, 1, 7, 8, 15, 16, 127, 128, 254, 255):
        for instruction in ('MVI A,', 'MVI M,', 'ADI ', 'IN ', 'OUT '):
            yield instruction + str(value)
    for value in (0, 1, 255, 256, 32767, 32768, 65534, 65535):
        for instruction in ('LXI H,', 'LXI SP,', 'LDA ', 'JMP ', 'CALL '):
            yield instruction + str(value)
    for vector in range(8):
        yield f'RST {vector}'
    yield 'start: LXI H,dest\nJMP start\ndest: RET'
    yield 'ORG 256\nstart: JMP dest\nJMP start\ndest: RET'


def compare_edges(spec):
    differences = count = 0
    for source in edge_cases():
        reference = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(reference)
        try:
            with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                reference.assemble([line.lower() + chr(10) for line in source.splitlines()])
            expected = reference.output
            for cpu in (i8080, i8085):
                actual = cpu.assemble(source)[0]
                if source.startswith('ORG 256'):
                    actual = actual[256:]
                if actual != expected:
                    differences += 1
                    print(f'DIFF {cpu.__name__} {source!r}: {actual.hex()} != {expected.hex()}')
                count += 1
        except (SystemExit, Exception) as error:
            differences += 1
            print(f'ERROR {source!r}: {error}')
    print(f'edge comparisons={count} differences={differences}')
    return differences


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('reference', type=pathlib.Path, help='Suite8080 checkout directory')
    args = parser.parse_args()
    path = args.reference / 'suite8080' / 'asm80.py'
    spec = importlib.util.spec_from_file_location('reference_asm80', path)
    if spec is None or spec.loader is None:
        parser.error(f'cannot load {path}')
    reference = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(reference)
    cases = list(vectors())
    # Suite8080 accepts decimal or suffix-based hex literals.
    lines = [re.sub(r'\$([0-9A-Fa-f]+)', lambda m: str(int(m[1], 16)),
                    source.lower()) + chr(10)
             for source, _ in cases]
    reference.assemble(lines)
    data = reference.output
    offset = differences = 0
    for (source, expected), line in zip(cases, lines):
        actual = i8080.assemble(source)[0]
        ref = data[offset:offset + len(expected)]
        if actual != ref or len(actual) != len(expected):
            differences += 1
            print(f'DIFF {source}: ours={actual.hex(" ")} reference={ref.hex(" ")}')
        offset += len(expected)
    print(f'cases={len(cases)} differences={differences} bytes={len(data)} expected_bytes={offset}')
    edges = compare_edges(spec)
    return int(bool(differences or len(data) != offset or edges))


if __name__ == '__main__':
    sys.exit(main())
