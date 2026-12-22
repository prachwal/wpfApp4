# bench — benchmark Dhrystone 2.1 dla 8086/8088 i 80286

Pakiet diagnostyk DOS i TOPBENCH opisuje [raport T72](../../../docs/emulation/dos-tools-t72.md).

Zestaw benchmarków porównujących wydajność CPU (Dhrystone 2.1, R. P. Weicker, public domain) kompilowanych Open Watcomem dla dwóch architektur:

- **`DHRY8.EXE`** — kompilacja dla 8086/8088 (`-0 -ms`), uruchamiana skryptem `BENCHALL.BAT` (wynik w `RESULT.TXT`),
- **`DHRY2.EXE`** — kompilacja dla 80286 (`-2 -ms`), uruchamiana skryptem `BENCH286.BAT` (wynik w `RESULT286.TXT`).

## Opis kodu

- [`dhry.h`](dhry/dhry.h) — definicje typów (`Enumeration`, `Record_Type`, `Arr_1_Dim`, `Arr_2_Dim`), stałych oraz makr pomiaru czasu dla DOS/Watcom (`TIME` przez `0040:006C`).
- [`dhry_1.c`](dhry/dhry_1.c) — główna pętla `main()`, alokacja rekordów `Ptr_Glob` / `Next_Ptr_Glob`, procedury `Proc_1`–`Proc_5` oraz pętla pomiarowa trwająca **364 tiki zegara BIOS** (~20 s przy `18,2065 Hz`). Wylicza `Dhrystones/s = runs * 18.2065 / ticks` oraz `DMIPS = Dhrystones/s / 1757` (odniesienie VAX 11/780).
- [`dhry_2.c`](dhry/dhry_2.c) — procedury pomocnicze `Proc_6`–`Proc_8`, `Func_1`–`Func_3` (operacje na tablicach, łańcuchach `strcmp` i typach wyliczeniowych).
- [`build.sh`](build.sh) — kompiluje `DHRY8.EXE` i `DHRY2.EXE` w WSL (Open Watcom `wcl`).
- [`fetch-landmark.sh`](fetch-landmark.sh) — pobiera opcjonalny test `SPEEDCOM` (Landmark System Speed Test v2.00).
- [`install.txt`](install.txt) — instaluje `DHRY8.EXE`, `DHRY2.EXE`, `BENCHALL.BAT` i `BENCH286.BAT` do `BENCH/`.
