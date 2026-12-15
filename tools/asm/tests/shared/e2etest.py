#!/usr/bin/env python3
"""End-to-end regression for the assembler CLIs (engine + both CPU definitions).

Every scenario drives the real wrapper scripts (tools/cdp1802/asm1802.py,
tools/mos6502/asm6502.py) as subprocesses with files on disk and checks the
produced artifacts: binary images, Intel HEX records (checksum-verified),
listings (cross-validated against the binary), symbol files, exit codes and
stderr messages. Covers encoding edge cases, file-format edges (CRLF, no
trailing newline, UTF-8 comments, empty files), INCL from a different CWD,
large programs, the 64 KiB image boundary, and every CLI error path.

Run:  python tools/asm/tests/e2etest.py
Exit code 0 = all scenarios green. Complements tools/asm/tests/selftest.py, which
tests the same engine in-process with byte-level assertions.
"""
from __future__ import annotations

import os
import re
import subprocess
import sys
import tempfile
import time

_HERE = os.path.dirname(os.path.abspath(__file__))
_ROOT = os.path.join(_HERE, '..', '..', '..', '..')
ASM1802 = os.path.join(_ROOT, 'tools', 'cdp1802', 'asm1802.py')
ASM6502 = os.path.join(_ROOT, 'tools', 'mos6502', 'asm6502.py')
FIXTURE = os.path.join(_ROOT, 'tests', 'Emulation', 'WpfApp4.Emu.Machines.Console1802.Tests',
                       'fixtures', 'asm')

E = chr(10)
CHECKS = 0
FAILURES: list[str] = []


def run_cli(script: str, source: str, *args: str, cwd: str | None = None):
    return subprocess.run([sys.executable, script, source, *args],
                          capture_output=True, text=True, cwd=cwd)


def ok(name: str, condition: bool, detail: str = ''):
    global CHECKS
    CHECKS += 1
    if not condition:
        FAILURES.append(f'{name}: {detail}')


def write(path: str, text: str, newline: str = '\n'):
    with open(path, 'w', newline=newline, encoding='utf-8') as handle:
        handle.write(text)


def parse_ihx(text: str) -> bytes:
    data = bytearray()
    for line in text.strip().splitlines():
        if not line.startswith(':'):
            raise ValueError(f'not an Intel HEX record: {line!r}')
        rec = bytes.fromhex(line[1:])
        length, addr_hi, addr_lo, rectype = rec[0], rec[1], rec[2], rec[3]
        payload = rec[4:4 + length]
        checksum = rec[4 + length]
        if ((-(sum(rec[:4 + length]))) & 0xFF) != checksum:
            raise ValueError(f'bad checksum in record: {line!r}')
        if rectype == 0x00:
            if len(data) != (addr_hi << 8) | addr_lo:
                raise ValueError(f'non-contiguous record at {addr_hi:02X}{addr_lo:02X}')
            data.extend(payload)
        elif rectype == 0x01:
            continue
        else:
            raise ValueError(f'unsupported record type {rectype}')
    return bytes(data)


LISTING_RE = re.compile(r'^(?P<src>[^:]+):(?P<line>\d+)\s+(?P<addr>[0-9A-F]{4}): (?P<bytes>(?:[0-9A-F]{2} )*)')


def listing_bytes(path: str) -> list[tuple[int, str, bytes]]:
    entries = []
    for line in open(path, encoding='utf-8').read().splitlines():
        m = LISTING_RE.match(line)
        if m:
            entries.append((int(m.group('addr'), 16), m.group('src'),
                            bytes.fromhex(m.group('bytes').replace(' ', ''))))
    return entries


def main():
    work = tempfile.mkdtemp(prefix='asm-e2e-')

    def src_path(name: str) -> str:
        return os.path.join(work, name)

    # ---- S1: happy path, committed fixture reproduces byte for byte ----
    fib_src = os.path.join(FIXTURE, 'fib.a90')
    fib_bin = os.path.join(FIXTURE, 'fib.bin')
    out = src_path('fib-out.bin')
    r = run_cli(ASM1802, fib_src, '-o', out, '--listing', src_path('fib.lst'),
                '--symbols', src_path('fib.sym'), cwd=work)
    ok('1802 fib exit code 0', r.returncode == 0, r.stderr)
    ok('1802 fib bytes match committed fixture',
       open(out, 'rb').read() == open(fib_bin, 'rb').read())
    ok('1802 fib reports byte count', 'bytes ->' in r.stdout, r.stdout)

    # ---- S2: listing cross-validates against the binary ----
    entries = listing_bytes(src_path('fib.lst'))
    ok('1802 fib listing non-empty', len(entries) > 20, str(len(entries)))
    image = open(out, 'rb').read()
    mismatches = [f'${addr:04X}' for addr, _src, data in entries
                  if image[addr:addr + len(data)] != data]
    ok('1802 fib listing bytes equal image at every address', not mismatches,
       ', '.join(mismatches[:5]))
    ok('1802 fib listing carries source:line',
       entries[0][1].endswith('.a90') and 'fib' in entries[0][1], str(entries[0]))

    # ---- S3: symbol file ----
    sym_lines = dict(re.findall(r'^(\w+) = \$([0-9A-F]{4})$',
                                open(src_path('fib.sym'), encoding='utf-8').read(), re.M))
    ok('1802 fib symbols N/TABLE', sym_lines.get('N') == '000C' and sym_lines.get('TABLE') == '1000',
       str(sym_lines))

    # ---- S4: Intel HEX output, checksums verified, round-trips to the bin ----
    r = run_cli(ASM1802, fib_src, '-o', src_path('fib.hex'), '--format', 'hex')
    ok('1802 fib hex exit code 0', r.returncode == 0, r.stderr)
    hex_text = open(src_path('fib.hex'), encoding='utf-8').read()
    try:
        decoded = parse_ihx(hex_text)
        ok('1802 hex checksums valid + round-trip equals bin', decoded == image)
        ok('1802 hex ends with EOF record', hex_text.strip().endswith(':00000001FF'))
    except ValueError as ex:
        ok('1802 hex checksums valid + round-trip equals bin', False, str(ex))
        ok('1802 hex ends with EOF record', False)

    # ---- S5: 6502 happy path with known bytes ----
    write(src_path('demo.a65'),
          '        ORG $0200' + E + 'start:  LDA #$01' + E + '        STA $10' + E
          + '        INC $10' + E + '        LDX $10' + E + '        BNE start' + E
          + '        RTS' + E)
    r = run_cli(ASM6502, src_path('demo.a65'), '-o', src_path('demo.bin'))
    ok('6502 demo exit code 0', r.returncode == 0, r.stderr)
    expected = bytes(0x200) + bytes.fromhex('A9 01 85 10 E6 10 A6 10 D0 F6 60')
    ok('6502 demo bytes', open(src_path('demo.bin'), 'rb').read() == expected)

    # ---- S6: INCL resolves relative to the source, independent of CWD ----
    write(src_path('consts.inc'), 'BASE EQU $0400' + E)
    write(src_path('main.a90'), '        INCL "consts.inc"' + E + '        ORG BASE' + E
          + '        LDI LO(BASE)' + E)
    r = run_cli(ASM1802, src_path('main.a90'), '-o', src_path('main.bin'), cwd=tempfile.gettempdir())
    ok('1802 INCL from foreign CWD exit code 0', r.returncode == 0, r.stderr)
    ok('1802 INCL from foreign CWD bytes',
       open(src_path('main.bin'), 'rb').read() == bytes(0x400) + bytes.fromhex('F8 00'))

    # ---- S7: CRLF source, no trailing newline, UTF-8 comments ----
    body = ('        ORG $0100' + E + '        LDI $41' + E + '        DB "OK"'
            + E + '        LDI $42')
    write(src_path('crlf.a90'), body, newline='\r\n')
    r = run_cli(ASM1802, src_path('crlf.a90'), '-o', src_path('crlf.bin'))
    ok('1802 CRLF source exit code 0', r.returncode == 0, r.stderr)
    ok('1802 CRLF source bytes',
       open(src_path('crlf.bin'), 'rb').read() == bytes(0x100) + bytes.fromhex('F8 41 4F 4B F8 42'))
    write(src_path('nonl.a90'), body)  # no trailing newline
    r = run_cli(ASM1802, src_path('nonl.a90'), '-o', src_path('nonl.bin'))
    ok('1802 source without trailing newline', r.returncode == 0
       and open(src_path('nonl.bin'), 'rb').read()
       == bytes(0x100) + bytes.fromhex('F8 41 4F 4B F8 42'), r.stderr)
    write(src_path('utf.a90'), '; komentarz z ąćęłńóśźż' + E + '        LDI $41' + E)
    r = run_cli(ASM1802, src_path('utf.a90'), '-o', src_path('utf.bin'))
    ok('1802 UTF-8 comment source', r.returncode == 0
       and open(src_path('utf.bin'), 'rb').read() == bytes.fromhex('F8 41'), r.stderr)

    # ---- S8: empty and trivial sources ----
    write(src_path('empty.a90'), '')
    r = run_cli(ASM1802, src_path('empty.a90'), '-o', src_path('empty.bin'))
    ok('1802 empty source -> empty bin', r.returncode == 0
       and open(src_path('empty.bin'), 'rb').read() == b'', r.stderr)
    write(src_path('onlycomments.a90'), '; one' + E + E + '; two' + E)
    r = run_cli(ASM1802, src_path('onlycomments.a90'), '-o', src_path('oc.bin'))
    ok('1802 comments-only source -> empty bin', r.returncode == 0
       and os.path.getsize(src_path('oc.bin')) == 0, r.stderr)
    write(src_path('endfirst.a90'), '        END' + E + '        LDI $99' + E)
    r = run_cli(ASM1802, src_path('endfirst.a90'), '-o', src_path('ef.bin'))
    ok('1802 END as first line stops assembly', r.returncode == 0
       and os.path.getsize(src_path('ef.bin')) == 0, r.stderr)

    # ---- S9: error paths via CLI (exit code 1, message on stderr) ----
    write(src_path('bad.a90'), '        LDI $05' + E + '        FOO 1' + E)
    r = run_cli(ASM1802, src_path('bad.a90'), '-o', src_path('bad.bin'))
    ok('1802 unknown mnemonic: rc 1', r.returncode == 1, str(r.returncode))
    ok('1802 unknown mnemonic: message with line', 'bad.a90:2' in r.stderr
       and 'unknown mnemonic' in r.stderr, r.stderr)
    ok('1802 unknown mnemonic: no traceback', 'Traceback' not in r.stderr)
    r = run_cli(ASM1802, src_path('no-such.a90'), '-o', src_path('x.bin'))
    ok('1802 missing source: rc 1, message', r.returncode == 1
       and 'Traceback' not in r.stderr and r.stderr.strip() != '', r.stderr)
    write(src_path('weird.a90'), '        LDI$05' + E)
    r = run_cli(ASM1802, src_path('weird.a90'), '-o', src_path('w.bin'))
    ok('1802 malformed line: rc 1, clean error', r.returncode == 1
       and 'cannot parse statement' in r.stderr and 'Traceback' not in r.stderr, r.stderr)
    write(src_path('unterm.a90'), '        IF 1' + E + '        DB 1' + E)
    r = run_cli(ASM1802, src_path('unterm.a90'), '-o', src_path('u.bin'))
    ok('1802 unclosed IF: rc 1 with location', r.returncode == 1
       and 'IF without matching ENDI' in r.stderr and 'unterm.a90:1' in r.stderr, r.stderr)
    r = run_cli(ASM1802, src_path('empty.a90'), '-o', os.path.join(work, 'no-dir', 'x.bin'))
    ok('1802 output into missing directory: rc 1, clean', r.returncode == 1
       and 'Traceback' not in r.stderr, r.stderr)
    r = run_cli(ASM6502, src_path('demo.a65'))
    ok('missing -o: argparse rc 2', r.returncode == 2, str(r.returncode))

    # ---- S10: 6502 branch boundary through the CLI ----
    write(src_path('b127.a65'),
          '        BNE fwd' + E + '        DB ' + ', '.join(['$EA'] * 127) + E
          + 'fwd:    NOP' + E)
    r = run_cli(ASM6502, src_path('b127.a65'), '-o', src_path('b127.bin'))
    ok('6502 branch +127 via CLI', r.returncode == 0
       and open(src_path('b127.bin'), 'rb').read()
       == bytes([0xD0, 0x7F]) + bytes([0xEA] * 127) + bytes([0xEA]), r.stderr)
    write(src_path('b129.a65'),
          '        BNE fwd' + E + '        DB ' + ', '.join(['$EA'] * 128) + E
          + 'fwd:    NOP' + E)
    r = run_cli(ASM6502, src_path('b129.a65'), '-o', src_path('b129.bin'))
    ok('6502 branch +129 rejected via CLI', r.returncode == 1 and 'out of range' in r.stderr,
       r.stderr)

    # ---- S11: large program (4000 instructions) ----
    big = ['        ORG $0200'] + ['        LDI $AA'] * 4000
    write(src_path('big.a90'), E.join(big) + E)
    started = time.monotonic()
    r = run_cli(ASM1802, src_path('big.a90'), '-o', src_path('big.bin'))
    elapsed = time.monotonic() - started
    image = open(src_path('big.bin'), 'rb').read()
    ok('1802 large program: size and speed', r.returncode == 0
       and len(image) == 0x200 + 8000, f'rc={r.returncode} size={len(image)}')
    ok('1802 large program under 10 s', elapsed < 10, f'{elapsed:.1f}s')

    # ---- S12: 64 KiB image boundary ----
    write(src_path('edge64k.a90'), '        ORG $FFFD' + E + '        LBR $0000' + E)  # ends at $10000
    r = run_cli(ASM1802, src_path('edge64k.a90'), '-o', src_path('e64.bin'))
    ok('1802 image ending at $10000 assembles (bin)', r.returncode == 0
       and len(open(src_path('e64.bin'), 'rb').read()) == 0x10000, r.stderr)
    r = run_cli(ASM1802, src_path('edge64k.a90'), '-o', src_path('e64.hex'), '--format', 'hex')
    ok('1802 64K image accepted by Intel HEX writer', r.returncode == 0, r.stderr)
    write(src_path('over64k.a90'), '        ORG $FFFE' + E + '        LBR $0000' + E)  # $10001
    r = run_cli(ASM1802, src_path('over64k.a90'), '-o', src_path('o64.hex'), '--format', 'hex')
    ok('1802 image over 64K rejected by Intel HEX writer', r.returncode == 1
       and 'does not fit Intel HEX' in r.stderr, r.stderr)

    # ---- S13: source file with spaces in the name ----
    write(src_path('my program.a90'), '        LDI $77' + E)
    r = run_cli(ASM1802, src_path('my program.a90'), '-o', src_path('spaced out.bin'))
    ok('1802 paths with spaces', r.returncode == 0
       and open(src_path('spaced out.bin'), 'rb').read() == bytes.fromhex('F8 77'), r.stderr)

    # ---- S14: 6502 error paths ----
    write(src_path('bad-zp.a65'), '        STA ($0200),Y' + E)
    r = run_cli(ASM6502, src_path('bad-zp.a65'), '-o', src_path('bz.bin'))
    ok('6502 pointer outside zero page: rc 1', r.returncode == 1
       and 'does not fit zero page' in r.stderr, r.stderr)
    write(src_path('bad-form.a65'), '        LDA ($10,X),Y' + E)
    r = run_cli(ASM6502, src_path('bad-form.a65'), '-o', src_path('bf.bin'))
    ok('6502 (expr,X),Y rejected: rc 1', r.returncode == 1
       and 'unsupported indirect' in r.stderr, r.stderr)

    print(f'e2etest: {CHECKS} checks, {len(FAILURES)} failures')
    for failure in FAILURES:
        print('  FAIL:', failure)
    return 1 if FAILURES else 0


if __name__ == '__main__':
    sys.exit(main())
