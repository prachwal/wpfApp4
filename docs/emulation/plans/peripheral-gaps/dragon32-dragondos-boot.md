# Odbiór DragonDOS dla Dragon 32

## Stan
Zweryfikowano przez MCP z tymczasowym ROM-em DragonDOS 1.0 i pustym obrazem VDK z dragontools. Rozruch, SAVE, zapis obrazu, wysunięcie, ponowne montowanie, DIR, LOAD i LIST zakończyły się powodzeniem. LIST pokazał `10 PRINT 12345`.

## Zakres
CoCoBus rozróżnia profil Dragon 32, mapuje kontroler pod FF40–FF43 i zatrzask FF48. Wymaga ROM-u ddos10.rom lub dragon-dos.rom. INTRQ po transferze sektora jest opóźnione o czas dwóch bajtów CRC. DRQ aktualizuje FIRQ procesora.

## Źródła techniczne
- [Opis mapy Dragon](https://dragon32.info/info/memmap.html) podaje rejestry i odsyła do dokumentacji WD2797.
- [Analiza kontrolera DragonDOS](https://www.kernelcrash.com/blog/emulating-roms-and-floppy-disks-on-the-dragon-32/2021/09/26/) opisuje różnice interfejsu dyskowego.
- [MAME kontroler CoCo](https://github.com/mamedev/mame/blob/master/src/devices/bus/coco/coco_fdc.cpp) służy do porównania sygnałów. Zweryfikować osobno mapowanie DragonDOS.

## Zadania
- [x] Dostarczyć tymczasowy ROM DragonDOS 1.0 i pusty obraz VDK. SHA-1 ROM-u `a8918c71d319237c1e3155bb38620acb114a80bc`.
- [x] Testy magistrali sprawdzają wybór gęstości, zapis i odczyt sektora oraz maskę NMI na bicie 5. DRQ jest podłączone do CB1 PIA pod `$FF23`.
- [x] Przez MCP uruchomić DOS, wyświetlić katalog, wczytać i zapisać program. Po wysunięciu zamontować obraz ponownie.
- [x] Ślad CPU i FDC ujawnił przedwczesne INTRQ po ostatnim bajcie. Testy sprawdzają opóźnienie CRC, FIRQ i odtworzenie migawki.

## Materiały testowe

- [ROM DragonDOS](https://colorcomputerarchive.com/repo/ROMs/XRoar/Dragon/DOS/)
- [Pusty obraz VDK](https://github.com/rolfmichelsen/dragontools/blob/master/DragonTools.test/Testdata/dragondos-empty.vdk)

