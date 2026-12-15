# Asembler Intel 80486

## Zakres

Dwuprzebiegowy asembler składni Intel obsługuje kod 16- i 32-bitowy.
Implementacja w [i80486.py](../asm/i80486.py) rozszerza
[moduł 80386](../asm/i80386.py) o `BSWAP`, `XADD`, `CMPXCHG`,
`INVD`, `WBINVD` i `INVLPG`.

## Uruchamianie

```powershell
python tools/asm/assemble.py 80486 program.asm -o program.bin
python tools/asm/assemble.py 80486 --bits 16 program.asm -o program.bin
python tools/asm/assemble.py 80486 program.asm -o program.hex --format hex --listing program.lst --symbols program.sym
```

```asm
        BSWAP EAX
        XADD EAX,EDX
        LOCK CMPXCHG DWORD [EBX+ECX*4+8],EAX
        INVLPG [EBX]
        RET
```

Domyślny tryb to 32 bity. Składnia operandów, skoków i dyrektyw jest taka
jak w [asemblerze 80386](../i80386/README.md). `BSWAP` przyjmuje wyłącznie
rejestr 32-bitowy. `INVLPG` wymaga operandu pamięciowego.

Instrukcje FPU obsługuje [moduł x87](../asm/assemblers/cpu_x87/README.md). Moduł nie obsługuje
`CPUID`, `RDTSC` ani niestandardowego kodowania `CMPXCHG486` z wczesnych
wersji procesora. Emituje standardowe kodowanie `CMPXCHG` z bajtami `0F B0/B1`.

## Weryfikacja

```powershell
python tools/asm/tests/cpu_80486/test_i80486.py
python tools/asm/tests/cpu_80486/compare_i80486.py PATH_TO_NASM_EXECUTABLE
python tools/asm/tests/cpu_80386/test_i80386.py
python tools/asm/tests/shared/selftest.py
python tools/asm/tests/shared/e2etest.py
```

Porównanie działa w obu trybach. Opcja `--bits` wybiera jeden z nich,
a `--verbose` pokazuje wszystkie różnice i błędy. NASM 3.02 używa poziomu
`CPU 486` dla większości przypadków. Dla standardowego `CMPXCHG` skrypt
ustawia `CPU 586`, ponieważ NASM oznacza tę instrukcję jako PENT.
Kodowanie sprawdzane jest nadal względem tych samych bajtów.

Testy obejmują granice krótkich skoków i przesunięć, kombinacje SIB,
prefiksy segmentów i rozmiarów oraz poprawne i niedozwolone użycia
`LOCK`. Niedozwolone użycia `LOCK` są odrzucane przez moduł 80486.

Listę instrukcji 486 potwierdza [dokumentacja Intela](https://bitsavers.trailing-edge.com/components/intel/80486/240440-002_i486_Microprocessor_Nov89.pdf).
