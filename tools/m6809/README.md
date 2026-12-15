# Motorola 6809 assembler

The CLI uses the shared two-pass assembler in `tools/asm`. The CPU definition
is in `tools/asm/assemblers/cpu_6809/assembler.py`. It targets the documented MC6809 instruction set.

```powershell
python tools/asm/assemble.py 6809 program.a09 -o program.bin --listing program.lst --symbols program.sym
python tools/asm/assemble.py 6809 program.a09 -o program.hex --format hex
```

## Operand syntax

| Form | Example | Meaning |
|---|---|---|
| Immediate | `LDA #$42`, `LDX #label` | 8- or 16-bit value |
| Direct | `LDA <$42` | Direct-page byte address |
| Extended | `LDA >$1234`, `LDA label` | 16-bit address |
| Indexed | `LDA ,X`, `LDA -4,Y`, `LDA D,U` | Register or offset |
| Auto-update | `LDA ,X++`, `LDA ,--S` | Update the index register |
| Indirect | `LDA [5,X]`, `LDA [$1234]` | Indirect address |
| PC-relative | `LEAX label,PCR` | Target address relative to the next instruction |
| Registers | `TFR X,Y`, `PSHS A,B,PC` | Transfer or stack mask |
| Branch | `BRA label`, `LBNE label` | Short or long relative branch |

Unqualified memory addresses use extended addressing. Numeric indexed offsets
select 5, 8 or 16 bits automatically. Use `<offset,X` for 8 bits or
`>offset,X` for 16 bits. Indirect indexed offsets use 8 or 16 bits.
Forward indexed references default to 16 bits unless explicitly forced.
The same forcing syntax applies to `label,PCR`.

The shared engine supports `ORG`, `EQU`, `SET`, `DB`, `DW`, `DS`,
`PAGE`, `ALIGN`, `IF`/`ELSE`/`ENDI`, `INCL` and `END`.
Words are emitted most significant byte first. Binary output includes padding
from address zero to `ORG`.

## Verification

```powershell
python tools/asm/tests/cpu_6809/test_m6809.py
python tools/asm/tests/shared/selftest.py
python tools/asm/tests/shared/e2etest.py
```

The 6809 tests check opcode pages, indexed postbytes, branch boundaries,
forward references, invalid operands and CLI output. Instruction encodings
follow the [Motorola MC6809 programming manual](https://www.maddes.net/m6809pm/appendix_c.htm).

## Independent comparison

The optional comparison script accepts a local checkout of
[CoCoAssembler](https://github.com/craigthomas/CoCoAssembler) or
[Spasm](https://github.com/smittytone/Spasm). Run it with the path to that checkout.

```powershell
python tools/asm/tests/cpu_6809/compare_m6809.py PATH_TO_COCOASSEMBLER
python tools/asm/tests/cpu_6809/compare_m6809.py PATH_TO_SPASM --spasm
```

The script exits with a nonzero status on any mismatch or reference error.
The reference projects are not bundled with this repository.

### asm6809 verification

The official [asm6809 2.17](https://www.6809.org.uk/asm6809/) Windows binary was
also tested in 6809 mode.

```powershell
python tools/asm/tests/cpu_6809/compare_m6809.py PATH_TO_ASM6809_EXE --asm6809
```

Of 375 cases, 374 produced identical bytes. The remaining case,
`LDA [target,PCR]` with a forward target, used a 16-bit displacement here
and an 8-bit displacement in asm6809. Both point to the target in their
respective binaries. Forward references retain the size reserved in pass one.
The verification also led to support for signed 8-bit immediates and the
no-offset encoding for `0,X`.

### Python reference checkouts

The following results are from the original 351-case comparison. The expanded
375-case suite additionally exercises offset boundaries and PCR forms.

On 2026-12-15, 351 cases were compared against each checkout.
CoCoAssembler (`01b14f79444aaa9f60ee38fbe8e9f1418d8e9e9e`) matched 347.
It omitted the S bit in `PSHU S`, `PULU S` and `PULU S,DP,CC`, and rejected
direct `NEG` because its opcode is zero. Spasm
(`ee173ce134cde84785a96fef0244f7b71187f2c4`) matched 317.
It encoded `-129,X` as `7F 7F` instead of `FF 7F` and used a three-byte
instruction length for the four-byte long conditional branches (28 mismatches).
It also rejected four `BRN`/`LBRN` cases and failed to parse `LDA [$1234]`.
The comparison translates `CWAI` to Spasm's `CWAIT` spelling.
The local encodings for these cases are covered by the byte-level tests.
