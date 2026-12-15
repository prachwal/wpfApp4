# Game Boy SM83 assembler

The CPU definition in `tools/asm/assemblers/cpu_sm83/assembler.py` targets the documented Game Boy
SM83 (LR35902) instruction set. The CLI uses the shared two-pass engine.

```powershell
python tools/asm/assemble.py sm83 program.asm -o program.bin
python tools/asm/assemble.py sm83 program.asm -o program.hex --format hex --listing program.lst --symbols program.sym
```

The instruction syntax follows RGBDS conventions. Memory operands use brackets,
and `JR` takes a target address. `RST` takes a vector address from 0 to 0x38
in steps of 8. Examples

```asm
        ORG 0x100
        LD HL,0xC000
        LD [HL+],A
        LDH [0xFF80],A
loop:   DEC B
        JR NZ,loop
        HALT
```

The shared engine supports `ORG`, `EQU`, `SET`, `DB`, `DW`, `DS`,
`PAGE`, `ALIGN`, `IF`/`ELSE`/`ENDI`, `INCL` and `END`.
Words are little-endian and binary output is padded from address zero to `ORG`.
The output is raw machine code. Cartridge headers, checksums and bank linking
are outside this CLI.

## Verification

```powershell
python tools/asm/tests/cpu_sm83/test_sm83.py
python tools/asm/tests/shared/selftest.py
python tools/asm/tests/shared/e2etest.py
python tools/asm/tests/cpu_sm83/compare_sm83.py PATH_TO_RGBDS_BIN_DIRECTORY
python tools/asm/tests/cpu_sm83/compare_sm83_wla.py PATH_TO_WLA_DX_BIN_DIRECTORY
```

The optional comparison runs [RGBDS](https://github.com/gbdev/rgbds)
`rgbasm` and `rgblink` and compares emitted bytes. The local tests cover
all documented base opcodes and all 256 CB-prefixed opcodes.

The WLA-DX comparison uses `wla-gb` and `wlalink`. Its adapter translates
bracketed operands to WLA syntax and emits `STOP 0` for the two-byte encoding.
WLA-DX 10.8 and RGBDS 1.0.4 each matched all 548 cases on 2026-12-15.
