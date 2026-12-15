# Intel 8086 assembler

The shared two-pass assembler supports documented 8086 instructions in
16-bit Intel syntax. The CPU definition is in `tools/asm/assemblers/cpu_8086/assembler.py`.

```powershell
python tools/asm/assemble.py 8086 program.asm -o program.bin
python tools/asm/assemble.py 8086 program.asm -o program.hex --format hex --listing program.lst --symbols program.sym
```

Example

```asm
        ORG 100H
        MOV AX,1234H
        MOV WORD [BX+SI+4],AX
        MOV DL,ES:[BX]
        ADD AX,1
        JNZ done
        JMP SHORT done
done:   HLT
```

Memory operands use `[BX+SI]`, `[BP+DI-4]`, or `[address]`.
Use `BYTE` or `WORD` for ambiguous memory operands and `FAR` for
indirect far calls or jumps. Immediate far pointers use `segment:offset`.
`JMP` defaults to near; `JMP SHORT` and conditional branches check the
signed 8-bit displacement. Symbolic effective-address displacements use
16 bits to keep their size stable across the two passes.

The engine supports `ORG`, `EQU`, `SET`, `DB`, `DW`, `DS`,
`PAGE`, `ALIGN`, `IF`/`ELSE`/`ENDI`, `INCL` and `END`.
Words are little-endian. Binary output is padded from address zero to `ORG`.
The CLI emits raw code or Intel HEX. It does not produce DOS EXE files.
8087 coprocessor instructions are supported through the [x87 module](../asm/assemblers/cpu_x87/README.md).
Later x86 extensions are outside this module.

## Verification

```powershell
python tools/asm/tests/cpu_8086/test_i8086.py
python tools/asm/tests/shared/selftest.py
python tools/asm/tests/shared/e2etest.py
python tools/asm/tests/cpu_8086/compare_i8086.py PATH_TO_NASM_EXECUTABLE
python tools/asm/tests/cpu_8086/compare_i8086_fasm.py PATH_TO_FASM_EXECUTABLE
```

The optional comparison uses [NASM](https://www.nasm.us/) with `BITS 16`
and `CPU 8086`. NASM 3.02 matched 3,168 cases on 2026-12-15.

[Flat Assembler](https://flatassembler.net/) 1.73.35 also matched all 3,168
cases in `use16` mode. The comparison translates explicit segment prefixes,
`XLAT` and far indirect operands to FASM syntax. FASM does not restrict
the instruction set to 8086, so the comparison uses the same 8086-only cases.
