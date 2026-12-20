# Odbiór DragonDOS dla Dragon 32

## Stan
Plan. Aktualizacja 2026-12-20.

## Zakres
CoCoBus rozróżnia profil Dragon 32, mapuje kontroler pod FF40–FF43 i zatrzask FF48. Wymaga ROM-u ddos10.rom lub dragon-dos.rom. Zapis sektorów jest dostępny. Rozruch rzeczywistego DragonDOS pozostaje do sprawdzenia.

## Źródła techniczne
- [Opis mapy Dragon](https://dragon32.info/info/memmap.html) podaje rejestry i odsyła do dokumentacji WD2797.
- [Analiza kontrolera DragonDOS](https://www.kernelcrash.com/blog/emulating-roms-and-floppy-disks-on-the-dragon-32/2021/09/26/) opisuje różnice interfejsu dyskowego.
- [MAME kontroler CoCo](https://github.com/mamedev/mame/blob/master/src/devices/bus/coco/coco_fdc.cpp) służy do porównania sygnałów. Zweryfikować osobno mapowanie DragonDOS.

## Zadania
- [ ] Przygotować lokalny ROM DragonDOS i zgodny obraz z programem testowym. Zapisać wersje i geometrię.
- [ ] Sprawdzić zachowanie zatrzasku, wyboru strony, gęstości, DRQ i przerwań według schematu WD2797.
- [ ] Przez MCP uruchomić DOS, wyświetlić katalog, wczytać i zapisać program. Po wysunięciu zamontować obraz ponownie.
- [ ] Porównać ślad rejestrów z dokumentacją przy rozbieżności. Dodać test regresyjny dla konkretnego przypadku.

