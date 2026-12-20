# MTX — zapis dysków SDX

## Stan

Wdrożono bufor zapisu, zachowanie obrazu w stanie maszyny i zapis z kontrolą konfliktu. Test CPU potwierdza zapis sektora. Sprawdzenie zapisu pliku i MCP pozostaje do wykonania.

## Zakres

SDX WD1793 0x10–0x13, sterowanie 0x14; obrazy obecnie tylko do odczytu.

## Pliki i implementacja

Obszar zmian: MtxBus.cs; Modules.Mtx; Devices.Floppy.

`MtxBus.In/Out` przekazuje 0x10–13 do `Wd1793`; 0x14 zawiera wybór napędu i strony oraz DRQ/INTRQ. Obecne obrazy SDX są tylko do odczytu.

- [ ] Porównać sterowanie SDX z MEMU i instrukcją. Podłączyć `IDiskImage.IsWritable` i `WriteSector` do istniejącego WD1793.
- [ ] W sesji modułu buforować zapis 160/320/640 KiB i zapisywać jawnie z kontrolą konfliktu pliku. Zachować geometrię oraz stan kontrolera.
- [ ] Test CPU zapisuje sektor, ponownie go czyta; sprawdzić ochronę zapisu, konflikt pliku i ponowne montowanie przez MCP.

## Odbiór

- [ ] Zapis sektora przez CPU, zapis obrazu i ponowny odczyt; test ochrony i konfliktu pliku przez MCP.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)

