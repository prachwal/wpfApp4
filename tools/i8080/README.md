# Intel 8080 and 8085 assemblers

Both CLIs use the shared two-pass engine in `tools/asm`. The 8085 definition
extends the 8080 instruction set with `RIM` and `SIM`. Undocumented opcodes
are excluded.

```powershell
python tools/asm/assemble.py 8080 program.asm -o program.bin
python tools/asm/assemble.py 8085 program.asm -o program.hex --format hex --listing program.lst --symbols program.sym
```

Use Intel register names. Register pairs are `B`, `D`, `H` and `SP`
for `LXI`, `INX`, `DCX` and `DAD`. Stack operations use `PSW` in place
of `SP`. `LDAX` and `STAX` accept `B` or `D`. `RST` takes a vector
number from 0 to 7.

```asm
        LXI H,1234H
        MVI A,0FFH
        MOV M,A
        HLT
```

Numbers may use Intel suffixes `H`, `B`, `O`/`Q` and `D`, or the
shared engine's `$hex`, `0xhex` and `%binary` syntax. Hex literals with
an Intel suffix start with a digit. Addresses and `DW` values use
little-endian byte order.

## Verification

```powershell
python tools/asm/tests/cpu_8080/test_intel8080.py
python tools/asm/tests/shared/selftest.py
python tools/asm/tests/shared/e2etest.py
python tools/asm/tests/cpu_8080/compare_intel8080.py PATH_TO_SUITE8080_CHECKOUT
```

The comparison uses [Suite8080](https://github.com/pamoroso/suite8080) as an
independent 8080 reference. The 8085-only instructions are checked against
their documented opcodes in the unit tests. Instruction definitions follow
the [Intel 8080/8085 programming manual](https://bitsavers.trailing-edge.com/pdf/intel/ISIS_II/9800301-04_8080_8085_Assembly_Language_Programming_Manual_May81.pdf).
