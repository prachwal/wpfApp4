# Intel 80286 assembler

The CPU definition in `tools/asm/assemblers/cpu_80286/assembler.py` extends the 8086 assembler with
documented 80186 and 80286 instructions. It uses 16-bit Intel syntax.

```powershell
python tools/asm/assemble.py 80286 program.asm -o program.bin
python tools/asm/assemble.py 80286 program.asm -o program.hex --format hex --listing program.lst --symbols program.sym
```

Example

```asm
        ORG 100H
        PUSHA
        LGDT [gdt_ptr]
        SMSW AX
        POPA
        RET
gdt_ptr:
        DW 23,0,0
```

The additional instructions include `ENTER`, `LEAVE`, `PUSHA`, `POPA`,
`BOUND`, immediate `PUSH`, three-operand `IMUL`, immediate shifts,
string I/O, and the 286 system instructions `ARPL`, `LAR`, `LSL`, `CLTS`,
`SGDT`, `SIDT`, `LGDT`, `LIDT`, `SLDT`, `STR`, `LLDT`, `LTR`, `SMSW`,
`LMSW`, `VERR` and `VERW`.

The 8086 operand and directive conventions also apply. Symbolic effective
addresses and immediates use 16 bits when their size is unknown in pass one.
`JMP SHORT` and conditional branches require an in-range displacement.
The CLI emits raw code or Intel HEX. It does not link DOS executables.
80287 instructions are available through the [x87 module](../asm/assemblers/cpu_x87/README.md).
Undocumented instructions such as `LOADALL` and later x86 extensions are
outside this module.

## Verification

```powershell
python tools/asm/tests/cpu_80286/test_i80286.py
python tools/asm/tests/cpu_8086/test_i8086.py
python tools/asm/tests/shared/selftest.py
python tools/asm/tests/shared/e2etest.py
python tools/asm/tests/cpu_80286/compare_i80286.py PATH_TO_NASM_EXECUTABLE
python tools/asm/tests/cpu_80286/compare_i80286.py PATH_TO_FASM_EXECUTABLE --fasm
```

The comparison uses NASM with `BITS 16` and `CPU 286`, or FASM with
`use16`. The FASM adapter forces a word immediate for the forward-label
`IMUL` case, matching the local assembler's two-pass sizing. Both references
matched 3,570 cases on 2026-12-15.
