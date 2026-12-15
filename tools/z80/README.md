# Zilog Z80 assembler

The CLI uses the shared two-pass engine and the CPU definition in
`tools/asm/assemblers/cpu_z80/assembler.py`. It targets documented Z80 instructions. Undocumented
instructions, including SLL and the IXH/IXL and IYH/IYL register forms, are
excluded.

```powershell
python tools/asm/assemble.py z80 program.asm -o program.bin
python tools/asm/assemble.py z80 program.asm -o program.hex --format hex --listing program.lst --symbols program.sym
```

Use Zilog syntax, including parentheses for indirect operands and signed
displacements for indexed memory.

```asm
        ORG 100H
        LD IX,table
        LD A,(IX+1)
        BIT 7,A
        JR Z,done
        RST 38H
done:   HALT
table:  DB 0,80H
```

`RST` takes the destination address (00H, 08H, …, 38H). `JR` and
`DJNZ` take a target address and check the signed 8-bit displacement from the
next instruction. Words are emitted little-endian. Binary output includes
padding from address zero to `ORG`.

The engine supports `ORG`, `EQU`, `SET`, `DB`, `DW`, `DS`,
`PAGE`, `ALIGN`, `IF`/`ELSE`/`ENDI`, `INCL` and `END`.
Numeric literals may use `$hex`, `0xhex`, `%binary` or Intel suffixes.

## Verification

```powershell
python tools/asm/tests/cpu_z80/test_z80.py
python tools/asm/tests/shared/selftest.py
python tools/asm/tests/shared/e2etest.py
python tools/asm/tests/cpu_z80/compare_z80.py PATH_TO_Z80ASM_CHECKOUT/Z80Asm.py
python tools/asm/tests/cpu_z80/compare_z80.py PATH_TO_PYZ80_CHECKOUT/src/pyz80/pyz80.py --pyz80
```

The optional comparison uses the independent
[Z80Asm](https://github.com/Memotech-Bill/Z80Asm) Python assembler.
Revision `9fca2c45b1dd3acf33b5eee5269a6078c5cf134e` emits
`ED 34 35` for `RETN` because its byte literal omits the second hex escape.
The comparison reports that specific reference error separately. The local
test checks `ED 45` against the
[Zilog Z80 CPU User Manual](https://www.zilog.com/docs/z80/um0080.pdf).

The same comparison also supports [pyz80](https://github.com/simonowen/pyz80).
At revision `f0645b17b92fef2cd3deb1e7d6d8f833fc7d458f`, all 1,138 cases
matched, including `RETN` and forward and backward relative branches.

## Pending upstream report

Status as of 2026-12-15 — **not submitted**. GitHub integration returned HTTP 403
and the browser required sign-in. Submit to
[Memotech-Bill/Z80Asm](https://github.com/Memotech-Bill/Z80Asm/issues/new).

Suggested title — **RETN emits ED 34 35 instead of ED 45**

At revision `9fca2c45b1dd3acf33b5eee5269a6078c5cf134e`,
`Z80Asm.py` line 685 contains `b'\xED45'`, which produces three bytes.
The entry should be `b'\xED\x45'`.

Minimal `test.asm`

```asm
        CSEG
        ORG 0
        RETN
        END
```

Run `python Z80Asm.py -s ZASM -t Z80 -b test.bin test.asm`.
Actual output is `ED 34 35`. Expected output is `ED 45`, confirmed by the
[Zilog manual](https://www.zilog.com/docs/z80/um0080.pdf) and pyz80.
