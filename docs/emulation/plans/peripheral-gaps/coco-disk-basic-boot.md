# Odbiór Disk BASIC CoCo

## Stan
Zweryfikowano przez MCP z tymczasowym ROM-em Disk BASIC 1.1 z archiwum CoCo. Rozruch pokazał nagłówek Disk Extended Color BASIC. Zapisano program, wysunięto i ponownie zamontowano dysk, a LOAD i LIST odtworzyły `10 PRINT 12345`. Obraz zawiera wpis `TEST.BAS`. ROM pozostaje opcjonalnym plikiem lokalnym.

## Zakres
CoCoBus ma opcjonalny kontroler WD1793, zatrzask FF40 i rejestry FF48–FF4B. DSK/VDK obsługują zapis sektorów. Otwarte pozostaje uruchomienie oryginalnego Disk BASIC z właściwym ROM-em i dyskiem.

## Źródła techniczne
- [MAME coco_fdc.cpp](https://github.com/mamedev/mame/blob/master/src/devices/bus/coco/coco_fdc.cpp) pokazuje zatrzask i sygnały kontrolera.
- [Disk BASIC disassembly](https://computerarcheology.com/CoCo/disk-basic-unravelled.pdf) pomaga prześledzić procedury ROM.
- [Mapa sprzętowa CoCo](https://www.lomont.org/software/misc/coco/Lomont_CoCoHardware_2.pdf) podaje adresy I/O.

## Zadania
- [x] Pozyskać tymczasowy ROM disk11.rom i utworzyć testowy obraz dysku. MD5 ROM-u `8cab28f4b7311b8df63c07bb3b59bfd5`.
- [x] Sprawdzić start, DIR, wczytanie programu, zapis pliku oraz ponowny odczyt po wysunięciu obrazu. DIR pokazał TEST po ponownym montowaniu.
- [x] Porównano dekoder z MAME. Poprawiono maskę NMI na bit 5, HALT na bit 7 oraz zwalnianie HALT przez DRQ i INTRQ.
- [x] Test CPU odczytuje cały sektor z HALT. Testy kontrolera sprawdzają zapis i ponowny odczyt, a testy modułu sprawdzają konflikt zapisu pliku.
- [x] Przez MCP zamontować dysk, wykonać SAVE, NEW, LOAD i LIST oraz zweryfikować zawartość po ponownym zamontowaniu.

## Źródło ROM-u

- [Archiwum CoCo](https://colorcomputerarchive.com/repo/ROMs/XRoar/CoCo/DOS/)

