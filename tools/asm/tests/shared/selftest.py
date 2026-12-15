#!/usr/bin/env python3
"""Exhaustive self-test for the shared assembler engine and both CPU definitions.

Every case asserts exact output bytes (or an exact error) - nothing here runs
on an emulated CPU. Covers: number formats, expression precedence and edge
cases, label/equate forms, all directives, INCL, conditional assembly,
endianness per CPU, all 255 CDP1802 opcodes, 6502 zero-page/absolute selection,
branch boundaries, Intel HEX, and the error paths.

Run:  python tools/asm/tests/selftest.py
Exit code 0 = all green. When run inside this repository it additionally
cross-checks the CDP1802 opcode set against src/Emulation Cdp1802Registry.cs,
and (when the Ophis assembler is installed) differential-assembles the MOS 6502.
"""
from __future__ import annotations

import os
import sys
import tempfile

_HERE = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, _HERE)

from assemblers.cpu_1802 import assembler as cdp1802
from assemblers.cpu_6502 import assembler as mos6502
from engine import AsmError, assemble, to_intel_hex

TESTS = 0
FAILURES: list[str] = []
E = chr(10)


def check_bytes(name: str, source: str, expected: bytes, cpu, base_dir: str = ''):
    global TESTS
    TESTS += 1
    try:
        data, _listing, _symbols, _entry = assemble(source, cpu, 'selftest', base_dir)
    except AsmError as ex:
        FAILURES.append(f'{name}: unexpected error: {ex}')
        return
    if data != expected:
        FAILURES.append(f'{name}: got {data.hex(" ")} want {expected.hex(" ")}')


def check_result(name: str, source: str, cpu, *, symbols: dict | None = None, entry: int | None = None):
    global TESTS
    TESTS += 1
    try:
        _data, _listing, got_symbols, got_entry = assemble(source, cpu, 'selftest')
    except AsmError as ex:
        FAILURES.append(f'{name}: unexpected error: {ex}')
        return
    if symbols:
        for key, value in symbols.items():
            if got_symbols.get(key) != value:
                FAILURES.append(f'{name}: symbol {key} = {got_symbols.get(key)!r}, want {value!r}')
    if entry is not None and got_entry != entry:
        FAILURES.append(f'{name}: entry = {got_entry!r}, want {entry!r}')


def check_error(name: str, source: str, cpu, needle: str, base_dir: str = ''):
    global TESTS
    TESTS += 1
    try:
        assemble(source, cpu, 'selftest', base_dir)
    except AsmError as ex:
        if needle not in str(ex):
            FAILURES.append(f'{name}: wrong error message: {ex}')
        return
    FAILURES.append(f'{name}: expected error containing {needle!r}, assembled cleanly')


def ophis_check():
    """Differential test against the Ophis assembler (pip: ophis-asm). Skips without it."""
    import shutil
    import subprocess
    subdir = 'Scripts' if os.name == 'nt' else 'bin'
    exe = 'ophis.exe' if os.name == 'nt' else 'ophis'
    ophis = shutil.which('ophis') or os.path.join(tempfile.gettempdir(), 'ophis-venv', subdir, exe)
    if not os.path.exists(ophis):
        print('Ophis cross-check: SKIPPED (ophis not installed)')
        return
    workdir = tempfile.mkdtemp(prefix='asm-xcheck-')
    # programs: (ophis source, our source, [(ref_offset, our_address), ...]).
    # Ophis concatenates .org segments without padding gaps, so multi-segment
    # programs compare segment by segment. Pointers for (zp),Y must be defined
    # before use (Ophis has no forward pointer resolution).
    programs = {
        'modes': (
            ('.org $0020' + E + 'ptr: .byte $30' + E + '.org $0200' + E
             + 'start:' + E + ' lda #$05' + E + ' sta $10' + E + ' lda table' + E
             + ' ldx #$00' + E + ' sta $1000,X' + E + ' sta $10,X' + E + ' ldy #$02' + E
             + ' ldx $10,Y' + E + ' lda (ptr),Y' + E + ' lda ($10,X)' + E + ' jmp ($1020)' + E
             + ' sta $1234' + E + 'loop:' + E + ' dey' + E + ' bne loop' + E + ' beq done' + E
             + 'done:' + E + ' rts' + E + 'table:' + E + ' .byte 1,2,3' + E,
             '        ORG $0020' + E + 'ptr:    DB $30' + E + '        ORG $0200' + E
             + 'start:  LDA #$05' + E + '        STA $10' + E
             + '        LDA table' + E + '        LDX #$00' + E + '        STA $1000,X' + E
             + '        STA $10,X' + E + '        LDY #$02' + E + '        LDX $10,Y' + E
             + '        LDA (ptr),Y' + E + '        LDA ($10,X)' + E + '        JMP ($1020)' + E
             + '        STA $1234' + E + 'loop:   DEY' + E + '        BNE loop' + E
             + '        BEQ done' + E + 'done:   RTS' + E + 'table:  DB 1,2,3' + E,
             [(0, 0x20, 1), (1, 0x200, 37)])),
        'data': (
            ('.org $0300' + E + ' .word $1234, $BEEF, table' + E + ' .byte $42, "OK", $7F, 2*3+1' + E
             + ' .byte $FF & $0F' + E + 'table:' + E + ' .byte $FF' + E,
             '        ORG $0300' + E + '        DW $1234, $BEEF, table' + E
             + '        DB $42, "OK", $7F, 2*3+1' + E + '        DB $FF AND $0F' + E
             + 'table:  DB $FF' + E,
             [(0, 0x300, 13)])),
        'branch+127': (
            ('.org $1000' + E + ' bne fwd' + E + ' .byte ' + ', '.join(['$EA'] * 127) + E
             + 'fwd:' + E + ' nop' + E,
             '        ORG $1000' + E + '        BNE fwd' + E + '        DB '
             + ', '.join(['$EA'] * 127) + E + 'fwd:    NOP' + E,
             [(0, 0x1000, 130)])),
        'branch-128': (
            ('.org $1000' + E + 'back:' + E + ' .byte ' + ', '.join(['$EA'] * 126) + E
             + ' bne back' + E,
             '        ORG $1000' + E + 'back:' + E + '        DB ' + ', '.join(['$EA'] * 126) + E
             + '        BNE back' + E,
             [(0, 0x1000, 128)])),
    }
    global TESTS
    for name, (oph_src, our_src, segments) in programs.items():
        oph_path = os.path.join(workdir, f'{name}.oph')
        our_path = os.path.join(workdir, f'{name}.a65')
        with open(oph_path, 'w') as handle:
            handle.write(oph_src)
        with open(our_path, 'w') as handle:
            handle.write(our_src)
        subprocess.run([ophis, oph_path, '-o', os.path.join(workdir, f'{name}-ophis.bin'),
                        '-q', '--no-branch-extend'], check=True)
        TESTS += 1
        try:
            data, _l, _s, _e = assemble(open(our_path).read(), mos6502.SPEC, f'{name}.a65', workdir)
        except AsmError as ex:
            FAILURES.append(f'Ophis {name}: our assembler failed: {ex}')
            continue
        reference = open(os.path.join(workdir, f'{name}-ophis.bin'), 'rb').read()
        mismatch = None
        for ref_offset, our_addr, ref_len in segments:
            if reference[ref_offset:ref_offset + ref_len] != data[our_addr:our_addr + ref_len]:
                mismatch = (ref_offset, our_addr)
                break
        if mismatch is None:
            print(f'Ophis cross-check {name}: IDENTICAL ({len(reference)} bytes)')
        else:
            FAILURES.append(f'Ophis {name}: differs in segment ref+{mismatch[0]} vs ${mismatch[1]:04X}')


def cdp1802_registry_crosscheck():
    """Cross-check the 1802 assembler opcode set against the C# registry (repo only)."""
    import re
    global TESTS
    registry_path = os.path.join(_HERE, '..', '..', 'src', 'Emulation',
                                 'WpfApp4.Emu.Cpu.Cdp1802', 'Decode', 'Cdp1802Registry.cs')
    if not os.path.exists(registry_path):
        print('Cdp1802Registry cross-check: SKIPPED (registry file not found)')
        return
    TESTS += 1
    text = open(registry_path, encoding='utf-8').read()
    registry = set()
    for m in re.finditer(r'Register\((0x[0-9A-Fa-f]{2}),\s*(\w+)', text):
        if m.group(2) != 'UndefinedHandler':
            registry.add(int(m.group(1), 16))
    for m in re.finditer(r'RegisterGroup\(0x([0-9A-Fa-f]),', text):
        registry.update(int(m.group(1), 16) * 16 + r for r in range(16))
    registry.discard(0x68)
    assembler = set()
    for base in cdp1802.REG_OPS.values():
        assembler.update(base + r for r in range(16))
    assembler.update(cdp1802.IMM_OPS.values())
    assembler.update(cdp1802.SHORT_BRANCHES.values())
    assembler.update(cdp1802.LONG_BRANCHES.values())
    assembler.update(cdp1802.SIMPLE_OPS.values())
    for port in range(1, 8):
        assembler.update((0x60 | port, 0x68 | port))
    assembler.add(0xD4)
    if assembler != registry:
        FAILURES.append(f'registry cross-check: assembler-only {sorted(assembler - registry)}, '
                        f'registry-only {sorted(registry - assembler)}')
    else:
        print(f'Cdp1802Registry cross-check: IDENTICAL ({len(assembler)} opcodes)')


def main():
    C = cdp1802.SPEC
    M = mos6502.SPEC

    # ---- S1: number formats and expressions (1802, LDI as the vehicle) ----
    expr_cases = {
        'LDI 0': 'F8 00', 'LDI 255': 'F8 FF', 'LDI 256': 'F8 00',          # 8-bit masking
        'LDI $ab': 'F8 AB', 'LDI $AB': 'F8 AB', 'LDI 0x1f': 'F8 1F',
        'LDI %1010': 'F8 0A', "LDI 'A'": 'F8 41', "LDI ' '": 'F8 20',
        'LDI 2+3*4': 'F8 0E', 'LDI (2+3)*4': 'F8 14', 'LDI 10/3': 'F8 03',
        'LDI 10 MOD 3': 'F8 01', 'LDI 1 OR 6 XOR 3 AND 2': 'F8 05',
        'LDI $FF AND $0F': 'F8 0F', 'LDI -1': 'F8 FF', 'LDI -2+1': 'F8 FF',
        'LDI HI($1234)': 'F8 12', 'LDI LO($1234)': 'F8 34',
        'LDI HI($1FF)': 'F8 01', 'LDI LO(LO($1234)+LO($1234))': 'F8 68',
        'LDI 65535+1': 'F8 00', 'LDI ((1))': 'F8 01', 'LDI 1+2+3+4': 'F8 0A',
        'LDI 2*3*4': 'F8 18', 'LDI 100-10-10': 'F8 50',
    }
    for source, hex_bytes in expr_cases.items():
        check_bytes(f'expr: {source}', f'        {source}' + E, bytes.fromhex(hex_bytes), C)

    # ---- S2: labels and equates ----
    check_result('label alone on line', 'lab:' + E, C, symbols={'lab': 0})
    check_bytes('label then instruction', 'lab:' + E + '        LDI $01' + E,
                bytes.fromhex('F8 01'), C)
    check_result('EQU no-colon form', 'VAL EQU $40' + E + '        LDI VAL' + E, C,
                 symbols={'VAL': 0x40})
    check_result('EQU colon form', 'VAL: EQU $40' + E, C, symbols={'VAL': 0x40})
    check_result('= synonym', 'VAL = $40' + E, C, symbols={'VAL': 0x40})
    check_bytes('SET redefinition', 'CNT SET 1' + E + '        LDI CNT' + E
                + 'CNT SET 2' + E + '        LDI CNT' + E, bytes.fromhex('F8 01 F8 02'), C)
    check_result('label named like a mnemonic', 'SEX:' + E + '        LDI SEX' + E, C,
                 symbols={'SEX': 0})
    check_bytes('label case-sensitive use', 'loop:' + E + '        LDI LO(loop)' + E,
                bytes.fromhex('F8 00'), C)
    check_error('label case-sensitive mismatch', 'loop:' + E + '        LDI LOOP' + E, C,
                'unknown symbol')
    check_error('duplicate EQU', 'X EQU 1' + E + 'X EQU 1' + E, C, 'duplicate label')
    check_error('duplicate label', 'X:' + E + 'X:' + E, C, 'duplicate label')
    check_error('EQU after SET is duplicate', 'X SET 1' + E + 'X EQU 1' + E, C, 'duplicate label')
    check_bytes('EQU usable before its definition (pass 2 sees it)',
                '        LDI VAL' + E + 'VAL EQU 1' + E, bytes.fromhex('F8 01'), C)
    check_bytes('star = current address', '        ORG $0100' + E + '        LDI LO(*)' + E,
                bytes(0x100) + bytes.fromhex('F8 00'), C)
    check_bytes('star arithmetic', '        ORG $0100' + E + '        BR *+2' + E,
                bytes(0x100) + bytes.fromhex('30 02'), C)
    check_result('label at ORG address', '        ORG $0204' + E + 'here:' + E, C,
                 symbols={'here': 0x0204})

    # ---- S3: directives ----
    check_bytes('ORG gap zero-filled', '        ORG $10' + E + '        DB 1' + E
                + '        ORG $20' + E + '        DB 2' + E,
                bytes(0x10) + bytes([1]) + bytes(0x0F) + bytes([2]), C)
    check_bytes('ORG to the same address is a no-op', '        ORG $10' + E + '        ORG $10' + E
                + '        DB 2' + E, bytes(0x10) + bytes([2]), C)
    check_error('ORG backwards', '        ORG $20' + E + '        ORG $10' + E, C, 'moves backwards')
    check_bytes('DB mixed forms', '        DB 1,"AB",$03' + E, bytes.fromhex('01 41 42 03'), C)
    check_bytes('DB semicolon inside string', '        DB "A;B"' + E, bytes.fromhex('41 3B 42'), C)
    check_bytes('semicolon inside char literal', "        LDI ';'" + E, bytes.fromhex('F8 3B'), C)
    check_bytes('apostrophe inside string', "        DB \"it's\"" + E, bytes.fromhex('69 74 27 73'), C)
    check_bytes('DB empty emits nothing', '        DB' + E, b'', C)
    check_bytes('DW big-endian (1802)', '        DW 1,$1234' + E, bytes.fromhex('00 01 12 34'), C)
    check_bytes('DW little-endian (6502)', '        DW 1,$1234' + E, bytes.fromhex('01 00 34 12'), M)
    check_bytes('DW forward reference', '        DW table' + E + 'table: DB $FF' + E,
                bytes([0x00, 0x02, 0xFF]), C)
    check_bytes('DS zeroes', '        DS 3' + E + '        DB 1' + E, bytes(3) + bytes([1]), C)
    check_bytes('DS zero', '        DS 0' + E + '        DB 1' + E, bytes([1]), C)
    check_bytes('DS expression', '        DS 2+1' + E, bytes(3), C)
    check_bytes('PAGE at page boundary', '        ORG $0100' + E + '        PAGE' + E
                + '        DB 1' + E, bytes(0x100) + bytes([1]), C)
    check_bytes('PAGE pads to boundary', '        DB 1' + E + '        PAGE' + E + '        DB 1' + E,
                bytes([1]) + bytes(255) + bytes([1]), C)
    check_bytes('ALIGN 8', '        DB 1' + E + '        ALIGN 8' + E + '        DB 1' + E,
                bytes([1]) + bytes(7) + bytes([1]), C)
    check_bytes('ALIGN 1 no-op', '        DB 1' + E + '        ALIGN 1' + E + '        DB 1' + E,
                bytes([1, 1]), C)
    check_bytes('TEXT alias of DB', '        TEXT "OK"' + E, b'OK', C)
    check_bytes('DC/BYTE/WORD/BLK aliases', '        DC 1' + E + '        BYTE 2' + E
                + '        WORD 3' + E + '        BLK 1' + E,
                bytes([1, 2, 0, 3, 0]), C)
    check_bytes('END stops assembly', '        DB 1' + E + '        END' + E
                + '        LDI NOSUCH' + E, bytes([1]), C)
    check_result('END with entry', '        ORG $0100' + E + '        END $0100' + E, C,
                 entry=0x0100)
    check_bytes('tabs and blank lines', E + '        ' + E + '        DB 1' + E, bytes([1]), C)
    check_bytes('full-line comment', '; nothing' + E + '        DB 1 ; trailing' + E, bytes([1]), C)
    check_bytes('mnemonic case-insensitive', '        ldi $01' + E + '        Ldi $02' + E,
                bytes.fromhex('F8 01 F8 02'), C)

    # ---- S4: INCL ----
    workdir = tempfile.mkdtemp(prefix='asm-selftest-')
    with open(os.path.join(workdir, 'c.inc'), 'w') as handle:
        handle.write('C_CONST EQU $03' + E)
    with open(os.path.join(workdir, 'b.inc'), 'w') as handle:
        handle.write('        INCL "c.inc"' + E + 'B_CONST EQU $02' + E)
    incl_src = ('        INCL "b.inc"' + E + 'A_CONST EQU $01' + E
                + '        LDI A_CONST+B_CONST+C_CONST' + E)
    check_bytes('INCL nested, path relative to includer', incl_src, bytes.fromhex('F8 06'), C,
                base_dir=workdir)
    check_error('INCL missing file', '        INCL "no_such_file.inc"' + E, C, 'cannot read')
    # INCL deeper than MAX_INCL_DEPTH is rejected
    chain_dir = os.path.join(workdir, 'chain')
    os.makedirs(chain_dir, exist_ok=True)
    depth = 12
    for level in range(depth):
        inner = ('        LDI $01' + E) if level == depth - 1 else \
                (f'        INCL "lvl{level + 1}.inc"' + E)
        with open(os.path.join(chain_dir, f'lvl{level}.inc'), 'w') as handle:
            handle.write(inner)
    check_error('INCL nested too deep', '        INCL "lvl0.inc"' + E, C,
                'nested deeper than', base_dir=chain_dir)

    # ---- S5: conditional assembly ----
    check_bytes('IF taken', '        IF 1' + E + '        LDI $01' + E + '        ELSE' + E
                + '        LDI $02' + E + '        ENDI' + E, bytes.fromhex('F8 01'), C)
    check_bytes('ELSE taken', '        IF 0' + E + '        LDI $01' + E + '        ELSE' + E
                + '        LDI $02' + E + '        ENDI' + E, bytes.fromhex('F8 02'), C)
    check_bytes('nested IF', '        IF 1' + E + '        IF 0' + E + '        LDI $01' + E
                + '        ELSE' + E + '        LDI $02' + E + '        ENDI' + E
                + '        ENDI' + E, bytes.fromhex('F8 02'), C)
    check_bytes('inactive block defines nothing', '        IF 0' + E + 'GHOST EQU 1' + E
                + 'ghostlab:' + E + '        ENDI' + E + '        DB 1' + E, bytes([1]), C)
    check_bytes('unknown symbol in dead IF is fine', '        IF 0' + E + '        LDI NOSUCH' + E
                + '        ENDI' + E + '        DB 1' + E, bytes([1]), C)
    check_result('IF with equate condition', 'FLAG EQU 1' + E + '        IF FLAG' + E
                 + '        DB $AA' + E + '        ENDI' + E, C)
    check_error('ELSE without IF', '        ELSE' + E, C, 'ELSE without IF')
    check_error('ENDI without IF', '        ENDI' + E, C, 'ENDI without IF')
    check_error('double ELSE', '        IF 1' + E + '        ELSE' + E + '        ELSE' + E
                + '        ENDI' + E, C, 'second ELSE')
    check_error('unclosed IF', '        IF 1' + E + '        DB 1' + E, C,
                'IF without matching ENDI')

    # ---- S6: CDP1802 exhaustive instruction set ----
    # page 1: every register/immediate/simple encoding
    lines1 = ['        ORG $0200']
    for mnemonic in sorted(cdp1802.REG_OPS):
        lines1 += [f'        {mnemonic} R{reg}' for reg in range(16) if mnemonic != 'LDN' or reg != 0]
    lines1 += [f'        {mnemonic} $AB' for mnemonic in sorted(cdp1802.IMM_OPS)]
    lines1 += [f'        {mnemonic}' for mnemonic in sorted(cdp1802.SIMPLE_OPS)]
    src1 = E.join(lines1) + E
    exp1 = bytearray()
    for mnemonic in sorted(cdp1802.REG_OPS):
        exp1 += bytes(cdp1802.REG_OPS[mnemonic] | reg for reg in range(16) if mnemonic != 'LDN' or reg != 0)
    for mnemonic in sorted(cdp1802.IMM_OPS):
        exp1 += bytes([cdp1802.IMM_OPS[mnemonic], 0xAB])
    for mnemonic in sorted(cdp1802.SIMPLE_OPS):
        exp1.append(cdp1802.SIMPLE_OPS[mnemonic])
    check_bytes('CDP1802 all reg/imm/simple instructions', src1, bytes(0x200) + bytes(exp1), C)

    # page 2: every short branch (backwards to 'page'), long branch, IO, SKP, CALL, LOAD
    lines2 = ['        ORG $0300', 'page:', '        BR page']
    lines2 += [f'        {mnemonic} page' for mnemonic in sorted(cdp1802.SHORT_BRANCHES)
               if mnemonic != 'BR']
    lines2 += [f'        {mnemonic} far' for mnemonic in sorted(cdp1802.LONG_BRANCHES)]
    for port in range(1, 8):
        lines2 += [f'        OUT {port}', f'        INP {port}']
    lines2 += ['        SKP', '        CALL far', '        LOAD R1,$1234', 'far:    END']
    src2 = E.join(lines2) + E
    exp2 = bytearray([0x30, 0x00])  # 1802 short branch stores the target's low byte
    for mnemonic in sorted(cdp1802.SHORT_BRANCHES):
        if mnemonic == 'BR':
            continue
        exp2 += bytes([cdp1802.SHORT_BRANCHES[mnemonic], 0x00])
    addr = 0x0300 + 2 + (len(cdp1802.SHORT_BRANCHES) - 1) * 2  # after the short branches
    far = addr + 8 * 3 + 14 + 1 + 3 + 6  # long branches, IO pairs, SKP, CALL, LOAD
    for mnemonic in sorted(cdp1802.LONG_BRANCHES):
        exp2 += bytes([cdp1802.LONG_BRANCHES[mnemonic], (far >> 8) & 0xFF, far & 0xFF])
    for port in range(1, 8):
        exp2 += bytes([0x60 | port, 0x68 | port])
    exp2.append(0x38)
    exp2 += bytes([0xD4, (far >> 8) & 0xFF, far & 0xFF])
    exp2 += bytes.fromhex('F8 12 B1 F8 34 A1')
    check_bytes('CDP1802 branches/io/macros', src2, bytes(0x300) + bytes(exp2), C)

    # alias equivalence: every alias assembles to exactly the canonical bytes
    alias_cases = {
        'BPZ page': 'BDF page', 'BGE page': 'BDF page',
        'BM page': 'BNF page', 'BL page': 'BNF page',
        'LSQ': 'LSIE', 'ADDI $AB': 'ADCI $AB', 'RSHR': 'SHRC', 'RSHL': 'SHLC',
        'EXIT': 'RETN',
    }
    # NBR/NLBR are NOT aliases: they have their own opcodes (0x38/0xC8) and are
    # covered by the full instruction-set tests above.
    for alias, canonical in alias_cases.items():
        frame = '        ORG $0300' + E + 'page:' + E + '        {}' + E + 'far:    END' + E
        expected = assemble(frame.format(canonical), C, 'selftest')[0]
        check_bytes(f'alias {alias} == {canonical}', frame.format(alias), expected, C)

    # ---- S7: CDP1802 boundaries and errors ----
    check_bytes('short branch with operand at page end',
                '        ORG $10FE' + E + '        BR $1000' + E,
                bytes(0x10FE) + bytes.fromhex('30 00'), C)
    check_bytes('branch from $xxFF to $yy00', '        ORG $10FF' + E + '        BR $1100' + E,
                bytes(0x10FF) + bytes.fromhex('30 00'), C)
    check_error('short branch leaves operand page', '        ORG $10FE' + E + '        BR $1100' + E, C,
                'leaves the page')
    check_error('LDN R0 is IDL', '        LDN R0' + E, C, 'LDN does not support R0')
    check_error('simple opcode rejects operand', '        NOP nonsense' + E, C, 'does not take an operand')
    check_error('SKP rejects operand', '        SKP nonsense' + E, C, 'does not take an operand')
    check_error('OUT 0', '        OUT 0' + E, C, 'port must be 1..7')
    check_error('OUT 8', '        OUT 8' + E, C, 'port must be 1..7')
    check_error('INP 0', '        INP 0' + E, C, 'port must be 1..7')
    check_error('register out of range', '        INC R16' + E, C, '0..15')
    check_error('missing register operand', '        INC' + E, C, 'register')
    check_error('two register operands', '        INC R1 R2' + E, C, 'register')
    check_bytes('LOAD expands to six bytes', '        LOAD R2,$FF00' + E,
                bytes.fromhex('F8 FF B2 F8 00 A2'), C)
    check_bytes('LOAD with expression', 'BASE EQU $1000' + E + '        LOAD R3,BASE+1' + E,
                bytes.fromhex('F8 10 B3 F8 01 A3'), C)
    check_bytes('CALL big-endian address', '        ORG $0200' + E + '        CALL $1234' + E,
                bytes(0x200) + bytes.fromhex('D4 12 34'), C)

    # ---- S8: MOS 6502 zero-page/absolute selection ----
    zp_cases = {
        'LDA #$10': 'A9 10', 'LDA $10': 'A5 10', 'LDA $1000': 'AD 00 10',
        'LDA $10,X': 'B5 10', 'LDA $1000,X': 'BD 00 10', 'LDA $1000,Y': 'B9 00 10',
        'LDA ($10,X)': 'A1 10', 'LDA ($10),Y': 'B1 10',
        'STA $10': '85 10', 'STA $1000': '8D 00 10', 'STA $1000,X': '9D 00 10',
        'STA $1000,Y': '99 00 10', 'STA $10,X': '95 10',
        'STA ($10),Y': '91 10', 'STA ($10,X)': '81 10',
        'STX $10': '86 10', 'STX $10,Y': '96 10', 'STX $1000': '8E 00 10',
        'STY $10': '84 10', 'STY $10,X': '94 10',
        'LDX #$00': 'A2 00', 'LDX $10,Y': 'B6 10', 'LDX $1000,Y': 'BE 00 10',
        'LDY #$00': 'A0 00', 'LDY $1000,X': 'BC 00 10',
        'JMP $1000': '4C 00 10', 'JMP ($1000)': '6C 00 10', 'JSR $1000': '20 00 10',
        'RTS': '60', 'BRK': '00', 'NOP': 'EA', 'INX': 'E8',
        'ASL': '0A', 'ASL A': '0A', 'ASL $10': '06 10', 'ASL $10,X': '16 10',
        'ASL $1000,X': '1E 00 10', 'ROR A': '6A',
    }
    for source, hex_bytes in zp_cases.items():
        check_bytes(f'6502: {source}', f'        {source}' + E, bytes.fromhex(hex_bytes), M)
    check_bytes('6502: equate known at pass 1 goes zero page',
                'PORT = $20' + E + '        LDA PORT' + E, bytes.fromhex('A5 20'), M)
    check_bytes('6502: forward label goes absolute',
                '        LDA table' + E + '        RTS' + E + 'table: DB $01' + E,
                bytes.fromhex('AD 04 00 60 01'), M)
    check_bytes('6502: immediate low and high forward references',
                '        LDA #LO(target)' + E + '        LDX #HI(target)' + E + 'target: NOP' + E,
                bytes.fromhex('A9 04 A2 00 EA'), M)
    check_error('6502: unknown immediate symbol reported strictly', '        LDA #NOWHERE' + E, M,
                'unknown symbol')
    check_bytes('6502: big literal goes absolute', '        LDA $1234' + E,
                bytes.fromhex('AD 34 12'), M)
    check_bytes('6502: SET snapshot - each line sees its own value',
                'P SET $10' + E + '        STA P' + E + 'P SET $2000' + E + '        NOP' + E,
                bytes.fromhex('85 10 EA'), M)
    check_error('6502: pointer outside zero page', '        LDA ($0200),Y' + E, M,
                'does not fit zero page')
    check_bytes('6502: branch offset +127',
                '        BNE fwd' + E + '        DB ' + ', '.join(['$EA'] * 127) + E
                + 'fwd:    NOP' + E,
                bytes([0xD0, 0x7F]) + bytes([0xEA] * 127) + bytes([0xEA]), M)
    check_bytes('6502: branch offset -128',
                '        ORG $1000' + E + 'back:' + E + '        DB ' + ', '.join(['$EA'] * 126) + E
                + '        BNE back' + E,
                bytes(0x1000) + bytes([0xEA] * 126) + bytes([0xD0, 0x80]), M)
    check_error('6502: branch +129 out of range', '        BNE fwd' + E
                + '        DB ' + ', '.join(['$EA'] * 128) + E + 'fwd:    NOP' + E, M,
                'out of range')
    check_error('6502: branch -129 out of range', 'back:' + E + '        DB '
                + ', '.join(['$EA'] * 127) + E + '        BNE back' + E, M, 'out of range')
    check_error('6502: unknown mnemonic', '        FOO $10' + E, M, 'unknown mnemonic')
    check_error('6502: missing operand', '        LDA' + E, M, 'needs an operand')
    check_error('6502: unknown symbol reported strictly', '        LDA NOWHERE' + E, M,
                'unknown symbol')
    check_error('6502: unknown branch symbol reported strictly', '        BNE NOWHERE' + E, M,
                'unknown symbol')
    check_error('6502: unbalanced parens', '        LDA ($10,Y' + E, M, 'unbalanced')
    check_error('6502: unsupported indirect form', '        LDA ($10,X),Y' + E, M, 'unsupported')
    check_bytes('6502: JMP indirect absolute, not zp-checked', '        JMP ($10)' + E,
                bytes.fromhex('6C 10 00'), M)

    # full 6502 table compiles; image size matches the mode table exactly
    OPERANDS = {'Imp': '', 'Acc': '', 'Imm': '#$AB', 'Zp': '$10', 'ZpX': '$10,X',
                'ZpY': '$10,Y', 'Abs': '$1000', 'AbsX': '$1000,X', 'AbsY': '$1000,Y',
                'Ind': '($1000)', 'IndX': '($10,X)', 'IndY': '($10),Y', 'Rel': 'near'}
    src = '        ORG $0200' + E
    expected_size = 0
    label_no = 0
    for mnemonic in sorted(mos6502.OPCODES):
        for mode, _op in mos6502.OPCODES[mnemonic]:
            operand = OPERANDS[mode]
            if mode == 'Rel':
                src += f'        {mnemonic} near{label_no}' + E + f'near{label_no}:' + E
                label_no += 1
            else:
                src += f'{mnemonic} {operand}'.strip().rjust(8) + E
            expected_size += mos6502.SIZE[mode]
    global TESTS
    TESTS += 1
    try:
        data, _l, _s, _e = assemble(src, M, 'selftest')
        if len(data) != 0x200 + expected_size:
            FAILURES.append(f'6502 full table: size {len(data)}, want {0x200 + expected_size}')
        elif data[0x200:0x202] != bytes([0x61, 0x10]):  # ADC ($10,X) sorts first
            FAILURES.append(f'6502 full table: first instruction is {data[0x200:0x202].hex()}, want 6110')
    except AsmError as ex:
        FAILURES.append(f'6502 full table: unexpected error: {ex}')

    # ---- S9: Intel HEX ----
    TESTS += 1
    ihx = to_intel_hex(bytes([0x00]))
    if ihx != ':0100000000FF' + E + ':00000001FF':
        FAILURES.append(f'intel hex single byte: {ihx!r}')
    TESTS += 1
    try:
        to_intel_hex(bytes(0x10001))
        FAILURES.append('intel hex overflow: no error for 64K+1 bytes')
    except AsmError:
        pass

    # ---- S10: expression error paths ----
    check_error('division by zero', '        LDI 1/0' + E, C, 'division by zero')
    check_error('modulo by zero', '        LDI 1 MOD 0' + E, C, 'modulo by zero')
    check_error('unbalanced parens', '        LDI (1+2' + E, C, 'missing ")"')
    check_error('stray close paren', '        LDI 1+2)' + E, C, 'trailing tokens')
    check_error('malformed number', '        LDI $' + E, C, 'cannot parse expression')
    check_error('ENDI without IF after block', '        IF 1' + E + '        ENDI' + E
                + '        ENDI' + E, C, 'ENDI without IF')

    from assemblers.cpu_68000 import assembler as m68000
    check_bytes('68000: move immediate long', 'MOVE.L #$12345678,D0',
                bytes.fromhex('203c12345678'), m68000.SPEC)
    check_bytes('68000: branch forward', 'BRA.S target' + E + 'NOP' + E + 'target: RTS',
                bytes.fromhex('60024e714e75'), m68000.SPEC)
    check_error('68000: short branch zero', 'BRA.S target' + E + 'target: NOP',
                m68000.SPEC, 'short branch')
    ophis_check()
    cdp1802_registry_crosscheck()

    print(f'selftest: {TESTS} checks, {len(FAILURES)} failures')
    for failure in FAILURES:
        print('  FAIL:', failure)
    return 1 if FAILURES else 0


if __name__ == '__main__':
    sys.exit(main())
