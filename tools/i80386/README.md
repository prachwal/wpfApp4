# Asembler Intel 80386

## Zakres

Dwuprzebiegowy asembler składni Intel obsługuje kod 16- i 32-bitowy.
Implementacja znajduje się w [i80386.py](../asm/i80386.py).
Domyślny tryb to 32 bity. Tryb określa domyślną szerokość operandu i adresu.

## Uruchamianie

```powershell
python tools/i80386/asm80386.py program.asm -o program.bin
python tools/i80386/asm80386.py --bits 16 program.asm -o program.bin
python tools/i80386/asm80386.py program.asm -o program.hex --format hex --listing program.lst --symbols program.sym
```

```asm
        MOV EAX,12345678H
        MOV EDX,[EBX+ECX*4+8]
        MOVZX ESI,BYTE [EDI]
        BT EAX,3
        JZ NEAR done
        REP MOVSD
done:   RET
value:  DD 12345678H
```

Obsługiwane są rejestry 8-, 16- i 32-bitowe, adresowanie 16-bitowe oraz
32-bitowe z SIB, prefiksy segmentów FS/GS, instrukcje systemowe i rejestry
CR, DR, TR dostępne w 80386. Dostępne są także dyrektywy wspólnego silnika,
między innymi `ORG`, `EQU`, `DB`, `DW`, `DD`, `DS` i `INCL`.

Skoki warunkowe bez kwalifikatora używają krótkiego przesunięcia.
Dla dłuższego skoku należy podać `NEAR`. Zwykły `JMP` używa kodowania
bliskiego, a `JMP SHORT` kodowania krótkiego. Adresy symboliczne w
operacjach pamięciowych mają ustaloną szerokość w pierwszym przebiegu.
Wynikiem jest surowy kod lub Intel HEX o rozmiarze do 64 KiB. Brak linkera
i obsługi instrukcji późniejszych procesorów oraz dyrektyw NASM `BITS` i
`SECTION`. Instrukcje koprocesora opisuje [moduł x87](../asm/x87.md).

## Weryfikacja

```powershell
python tools/asm/test_i80386.py
python tools/asm/compare_i80386.py PATH_TO_NASM_EXECUTABLE
python tools/asm/selftest.py
python tools/asm/e2etest.py
```

Porównanie uruchamia NASM z `CPU 386` w obu trybach. Opcja `--bits`
ogranicza tryb, a `--verbose` wypisuje wszystkie różnice. NASM 3.02
potwierdził 8420 zgodnych kodowań w zestawie testowym.
