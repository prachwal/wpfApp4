#!/usr/bin/env python3
"""Compare x87 encodings with NASM and optionally FASM."""
import argparse
import pathlib
import re
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / 'cpu_80386'))
from compare_i80386 import reference_bytes as nasm_bytes


def cases(level):
    yield from ('FWAIT', 'FNOP', 'FABS', 'FCHS', 'FDECSTP', 'FINCSTP',
                'FSQRT', 'FRNDINT', 'FSCALE', 'FPREM', 'FXAM', 'FTST',
                'F2XM1', 'FYL2X', 'FYL2XP1', 'FPTAN', 'FPATAN', 'FXTRACT',
                'FLD1', 'FLDL2T', 'FLDL2E', 'FLDPI', 'FLDLG2', 'FLDLN2',
                'FLDZ', 'FCOMPP', 'FINIT', 'FNINIT', 'FCLEX', 'FNCLEX')
    if level == 8087:
        yield from ('FENI', 'FNENI', 'FDISI', 'FNDISI')
    if level == 80287:
        yield 'FSETPM'
    if level >= 80287:
        yield from ('FSTSW AX', 'FNSTSW AX')
    if level >= 80387:
        yield from ('FSIN', 'FCOS', 'FSINCOS', 'FPREM1', 'FUCOMPP')
    for i in range(8):
        reg = f'ST({i})'
        for op in ('FLD', 'FST', 'FSTP', 'FXCH', 'FFREE', 'FCOM', 'FCOMP'):
            yield f'{op} {reg}'
        for op in ('FADD', 'FMUL', 'FSUB', 'FSUBR', 'FDIV', 'FDIVR'):
            yield f'{op} ST0,{reg}'
            if i:
                yield f'{op} {reg},ST0'
        for op in ('FADDP', 'FMULP', 'FSUBP', 'FSUBRP', 'FDIVP', 'FDIVRP'):
            yield f'{op} {reg},ST0'
        if level >= 80387:
            for op in ('FUCOM', 'FUCOMP'):
                yield f'{op} {reg}'
    addresses = ('[BX+SI]', '[BP-128]', '[1234H]', '[EAX]', '[ESP]',
                 '[EBP+ECX*4+128]', 'FS:[EBX+EDX*8-129]')
    for address in addresses:
        for op in ('FLD', 'FSTP'):
            for size in ('DWORD', 'QWORD', 'TWORD'):
                yield f'{op} {size} {address}'
        yield f'FST DWORD {address}'
        yield f'FST QWORD {address}'
        for op in ('FADD', 'FMUL', 'FCOM', 'FCOMP', 'FSUB', 'FSUBR', 'FDIV', 'FDIVR'):
            for size in ('DWORD', 'QWORD'):
                yield f'{op} {size} {address}'
        for op in ('FILD', 'FISTP'):
            for size in ('WORD', 'DWORD', 'QWORD'):
                yield f'{op} {size} {address}'
        yield f'FIST WORD {address}'
        yield f'FIST DWORD {address}'
        yield f'FBLD TWORD {address}'
        yield f'FBSTP TWORD {address}'
        for op in ('FIADD', 'FIMUL', 'FICOM', 'FICOMP', 'FISUB', 'FISUBR', 'FIDIV', 'FIDIVR'):
            for size in ('WORD', 'DWORD'):
                yield f'{op} {size} {address}'
        for op in ('FLDCW', 'FSTCW', 'FNSTCW', 'FSTSW', 'FNSTSW'):
            yield f'{op} WORD {address}'
        for op in ('FLDENV', 'FSTENV', 'FNSTENV', 'FSAVE', 'FNSAVE', 'FRSTOR'):
            yield f'{op} {address}'


def reference_syntax(sample):
    # NASM and FASM spell stack registers st0..st7.
    return re.sub(r'ST\(([0-7])\)', r'ST\1', sample)


def equivalent_encoding(sample, ours, reference):
    # Both register directions encode the same operation when both operands are ST(0).
    match = re.fullmatch(r'(FADD|FMUL|FSUB|FSUBR|FDIV|FDIVR) ST0,ST\(0\)', sample)
    if not match:
        return False
    alternatives = {
        'FADD': ('d8c0', 'dcc0'), 'FMUL': ('d8c8', 'dcc8'),
        'FSUB': ('d8e0', 'dce8'), 'FSUBR': ('d8e8', 'dce0'),
        'FDIV': ('d8f0', 'dcf8'), 'FDIVR': ('d8f8', 'dcf0'),
    }
    return ours.hex() in alternatives[match[1]] and reference.hex() in alternatives[match[1]]


def fasm_bytes(executable, sources, bits):
    with tempfile.TemporaryDirectory() as temp:
        root = pathlib.Path(temp)
        source, output = root / 'test.asm', root / 'test.bin'
        lines = ['format binary', f'use{bits}']
        for i, sample in enumerate(sources):
            sample = re.sub(r'\b(ES|CS|SS|DS|FS|GS):\[([^\]]+)\]', r'[\1:\2]', reference_syntax(sample))
            lines.extend((f'__case_{i}:', sample))
        lines.extend(('__case_end:', 'dd ' + ','.join(
            [f'__case_{i}' for i in range(len(sources))] + ['__case_end'])))
        source.write_text(chr(10).join(lines) + chr(10), encoding='ascii')
        result = subprocess.run([str(executable), str(source), str(output)],
                                capture_output=True, text=True)
        if result.returncode or not output.exists():
            raise RuntimeError(result.stdout + result.stderr)
        binary = output.read_bytes()
        size = 4 * (len(sources) + 1)
        offsets = struct.unpack('<' + 'I' * (len(sources) + 1), binary[-size:])
        return [binary[a:b] for a, b in zip(offsets, offsets[1:])]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('nasm', type=pathlib.Path)
    parser.add_argument('--fasm', type=pathlib.Path)
    parser.add_argument('--level', type=int, choices=(8087, 80287, 80387, 80486))
    parser.add_argument('--bits', type=int, choices=(16, 32))
    parser.add_argument('--verbose', action='store_true')
    args = parser.parse_args()
    from assemblers.cpu_x87.assembler import encode_x87

    failed = False
    for level in ((args.level,) if args.level else (8087, 80287, 80387, 80486)):
        for bits in ((args.bits,) if args.bits else ((16,) if level < 80387 else (16, 32))):
            if bits == 32 and level < 80387:
                parser.error('32-bit addressing requires 80387 or later')
            samples = list(cases(level))
            if level < 80387:
                # These FPUs are paired with 16-bit CPUs.
                samples = [s for s in samples if not any(r in s for r in ('EAX', 'ESP', 'EBP', 'ECX', 'EDX', 'EBX', 'FS:'))]
            for name in (('NASM', 'FASM') if args.fasm else ('NASM',)):
                matches = equivalents = differences = errors = 0

                def compare(batch):
                    nonlocal matches, equivalents, differences, errors
                    try:
                        actual = []
                        for sample in batch:
                            mnemonic, _, operand = sample.partition(' ')
                            result = encode_x87(mnemonic, operand, {}, 0, True, bits, level)
                            if result is None:
                                raise ValueError(f'unknown mnemonic {mnemonic}')
                            actual.append(result)
                        # NASM's CPU filter classifies some x87 opcodes by the
                        # integer CPU generation, so use 386 for reference.
                        expected = (nasm_bytes(args.nasm.resolve(), list(map(reference_syntax, batch)), bits, cpu=386)
                                    if name == 'NASM' else fasm_bytes(args.fasm.resolve(), batch, bits))
                    except Exception as error:
                        if len(batch) > 1:
                            middle = len(batch) // 2
                            compare(batch[:middle])
                            compare(batch[middle:])
                        else:
                            errors += 1
                            if args.verbose or errors <= 10:
                                print(f'{name} ERROR {level}/{bits} {batch[0]}: {error}')
                        return
                    for sample, ours, reference in zip(batch, actual, expected):
                        if ours == reference:
                            matches += 1
                        elif equivalent_encoding(sample, ours, reference):
                            equivalents += 1
                        else:
                            differences += 1
                            if args.verbose or differences <= 10:
                                print(f'{name} DIFF {level}/{bits} {sample}: '
                                      f'ours={ours.hex()} reference={reference.hex()}')

                for start in range(0, len(samples), 64):
                    compare(samples[start:start + 64])
                print(f'{name} level={level} bits={bits} matches={matches} equivalent={equivalents} '
                      f'differences={differences} errors={errors}')
                failed |= bool(differences or errors)
    return int(failed)


if __name__ == '__main__':
    sys.exit(main())
