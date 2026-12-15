# Assemblers

Use the common entry point with a processor name, source file and output path.

```powershell
python tools/asm/assemble.py 68000 program.asm -o program.bin --listing program.lst
python tools/asm/assemble.py 80386 program.asm -o program.bin --bits 16 --fpu 80387
python tools/asm/assemble.py --help
python tools/asm/assemble.py 68000 --help
```

Supported processors are `1802`, `6502`, `8080`, `8085`, `8086`,
`80286`, `80386`, `80486`, `68000`, `6809`, `sm83` and `z80`.
The x87 level is selected with `--fpu` on supported Intel CPUs. Existing
processor-specific CLI scripts forward to the common entry point.

Each implementation lives in `assemblers/cpu_<processor>/assembler.py`.
Tests and reference comparisons live in `tests/cpu_<processor>/`, with
shared engine and CLI tests in `tests/shared/`.

```powershell
python -m unittest discover -s tools/asm/tests -p "test_*.py"
python tools/asm/tests/shared/selftest.py
python tools/asm/tests/shared/e2etest.py
```

Reference comparisons require the corresponding external assembler. See the
processor README files and [MC68000 documentation](assemblers/cpu_68000/README.md)
for their commands.
