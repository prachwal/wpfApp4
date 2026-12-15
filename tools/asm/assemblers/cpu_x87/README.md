# Asembler x87

## Zakres

[Moduł x87](assembler.py) koduje instrukcje koprocesorów 8087, 80287, 80387
oraz FPU 80486. Jest dostępny w asemblerach 8086, 80286, 80386 i 80486.
Domyślny poziom odpowiada procesorowi. Opcja `--fpu` wybiera dostępny
podzbiór instrukcji lub wyłącza x87 przez `none`.

```powershell
python tools/asm/assemble.py 80486 program.asm -o program.bin
python tools/asm/assemble.py 80486 --fpu 80387 --bits 16 program.asm -o program.bin
python tools/asm/assemble.py 8086 --fpu 8087 program.asm -o program.bin
```

```asm
        FLD DWORD [value]
        FADD QWORD [other]
        FSTP DWORD [result]
        FNSTSW AX
        RET
value:  DD 0
other:  DW 0,0,0,0
result: DD 0
```

W trybie 8086 przykład z `FNSTSW AX` wymaga 80287 lub nowszego FPU.
Rejestry stosu można zapisać jako `ST(0)`–`ST(7)` lub `ST0`–`ST7`.
Operandy pamięciowe przyjmują `WORD`, `DWORD`, `QWORD` i `TWORD`
tam, gdzie instrukcja obsługuje dany format. Warianty oczekujące, np.
`FSTCW`, emitują bajt `9B` przed kodem operacji. Warianty `FN...`
pomijają ten bajt.

Instrukcje specyficzne dla późniejszych procesorów, np. `FCOMI`
i `FISTTP`, pozostają poza zakresem. Instrukcje sterujące 8087
oraz `FSETPM` są przyjmowane na poziomie, na którym mają znaczenie
sprzętowe. W Pythonie parametr `fpu` funkcji `assemble` odpowiada
opcji CLI.

## Weryfikacja

```powershell
python tools/asm/tests/cpu_x87/test_x87.py
python tools/asm/tests/cpu_x87/compare_x87.py PATH_TO_NASM --fasm PATH_TO_FASM
```

Porównanie sprawdza kodowania z NASM i opcjonalnie FASM. Dwa równoważne
kodowania operacji rejestrowych z oboma operandami `ST(0)` są liczone
oddzielnie. Opcje `--level`, `--bits` i `--verbose` ograniczają zakres
lub pokazują szczegóły różnic.
