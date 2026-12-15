# Motorola MC68000 assembler

Run from the repository root

```powershell
python tools/asm/assemble.py 68000 program.asm -o program.bin --listing program.lst --symbols program.sym
```

The output is raw big-endian machine code. The shared directives include
`ORG`, `EQU`, `DB`, `DW`, `DD`, `DS`, `ALIGN`, `INCL` and `END`.

Use Motorola syntax, for example

```asm
        MOVE.L #$12345678,D0
        LEA $1000.L,A0
loop:   MOVE.B (A0)+,D1
        BRA.S loop
```

Sizes are `.B`, `.W` and `.L` where supported. The default size is word.
Absolute addresses default to long; append `.W` to force a short address.
Indexed forms include `4(A0,D1.W)` and `label(PC)`. PC-relative operands
and branches take target addresses. Branches default to word displacement,
with `.S` or `.B` selecting a short branch. No 68020 scaled indexes or
later instructions are supported.

Run `python tools/asm/tests/cpu_68000/test_m68000.py` for focused tests. On Windows,
`python tools/asm/tests/cpu_68000/compare_m68000.py` compares encodings with GNU binutils
in the default WSL distribution. It requires `m68k-linux-gnu-as` and
`m68k-linux-gnu-objcopy`.

An independent comparison with ClownAssembler can be run on Windows with
`python tools/asm/tests/cpu_68000/compare_m68000_clown.py /path/to/clownassembler`, where
the executable path is in WSL. The comparator shares its instruction cases
with the GNU as comparison.

Boundary comparisons can be run with
`python tools/asm/tests/cpu_68000/compare_m68000_edges.py` for GNU as or add
`--clown /path/to/clownassembler` for ClownAssembler. The report separates
exact matches from byte-immediate encodings whose unused upper byte differs.
Forced short absolute addresses must fit a sign-extended 16-bit value.
