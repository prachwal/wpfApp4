# Odbiór Disk BASIC CoCo

## Stan
Plan. Aktualizacja 2026-12-20.

## Zakres
CoCoBus ma opcjonalny kontroler WD1793, zatrzask FF40 i rejestry FF48–FF4B. DSK/VDK obsługują zapis sektorów. Otwarte pozostaje uruchomienie oryginalnego Disk BASIC z właściwym ROM-em i dyskiem.

## Źródła techniczne
- [MAME coco_fdc.cpp](https://github.com/mamedev/mame/blob/master/src/devices/bus/coco/coco_fdc.cpp) pokazuje zatrzask i sygnały kontrolera.
- [Disk BASIC disassembly](https://computerarcheology.com/CoCo/disk-basic-unravelled.pdf) pomaga prześledzić procedury ROM.
- [Mapa sprzętowa CoCo](https://www.lomont.org/software/misc/coco/Lomont_CoCoHardware_2.pdf) podaje adresy I/O.

## Zadania
- [ ] Zebrać zgodne lokalne ROM-y disk11.rom lub disk.rom i testowy obraz dysku. Zapisać wersję ROM-u i geometrię w wynikach.
- [ ] Sprawdzić start, DIR, wczytanie programu, zapis pliku oraz ponowny odczyt po wysunięciu obrazu.
- [ ] Przy błędzie porównać wybór napędu, stronę, gęstość, DRQ, NMI i sterowanie HALT z MAME oraz śladem rejestrów.
- [ ] Poprawić wyłącznie potwierdzone różnice. Dodać test regresyjny kontrolera i konfliktu zapisu pliku.
- [ ] Przez MCP zamontować dysk, wykonać polecenia i zweryfikować zawartość po ponownym zamontowaniu.

