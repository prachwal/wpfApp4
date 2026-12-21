# MTX — zapis dysków SDX

## Stan

Wdrożono bufor zapisu, zachowanie obrazu w stanie maszyny i zapis z kontrolą konfliktu. Test CPU potwierdza zapis sektora. Testy modułu sprawdzają zapis konfliktowy i ponowne montowanie dla 160/320/640 KiB. MCP z ROM-em typu 07 i dyskiem z MEMU potwierdziło zapis programu, zmianę obrazu, ponowne montowanie i odczyt przez `USER LOAD` oraz `LIST`. Osobne próby potwierdziły zachowanie zmienionego zewnętrznie pliku w kopii konfliktowej i odmowę zapisu dysku tylko do odczytu.

## Zakres

SDX WD1793 0x10–0x13, sterowanie 0x14; obrazy 160/320/640 KiB obsługują zapis, o ile plik jest zapisywalny.

## Pliki i implementacja

Obszar zmian: MtxBus.cs; Modules.Mtx; Devices.Floppy.

`MtxBus.In/Out` przekazuje 0x10–13 do `Wd1793`; 0x14 zawiera wybór napędu i strony oraz DRQ/INTRQ.

- [x] Porównać sterowanie SDX z MEMU i instrukcją. Podłączyć `IDiskImage.IsWritable` i `WriteSector` do istniejącego WD1793.
- [x] W sesji modułu buforować zapis 160/320/640 KiB i zapisywać jawnie z kontrolą konfliktu pliku. Zachować geometrię oraz stan kontrolera.
- [x] Test CPU zapisuje sektor, ponownie go czyta; sprawdzić ochronę zapisu, konflikt pliku i ponowne montowanie przez MCP.

## Odbiór

- [x] Zapis sektora przez CPU, zapis obrazu i ponowny odczyt; test ochrony i konfliktu pliku przez MCP.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)

