# Einstein — rozruch dysku

## Stan

Plan, aktualizacja 2026-12-20.

## Zakres

WD1793; porty według mapy magistrali projektu, DSK tylko odczyt. TC-01 ma napęd 3 calowy.

## Pliki i implementacja

Obszar zmian: EinsteinBus.cs; Modules.Einstein.

MAME `src/mame/tatung/einstein.cpp` jest odniesieniem dla mapy I/O i linii FDC. Lokalny `EinsteinBus.In/Out` mapuje 0x18–1B na WD1793 i 0x23 na wybór napędu, strony i silnika. `CpcDskDiskImage` adaptuje sektory DSK.

- [ ] Porównać dekoder 0x23 i geometrię sektorów z MAME oraz schematem. Sprawdzić `InsertDisk` i `CpcDskDiskImage.ReadSector` dla numeracji sektorów.
- [ ] Uruchomić MOS z kompatybilnym DSK; logować komendy, DRQ, INTRQ oraz wybór strony. Naprawić rozbieżności potwierdzone śladem.
- [ ] MCP: rozruch, katalog, wczytanie programu, brak sektora i wysunięcie dysku.

## Odbiór

- [ ] MCP: uruchomienie MOS, odczyt katalogu i programu; test nieobecnego sektora.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp)
- [Dokumentacja sprzętowa](https://markfixesstuff.com/wp-content/uploads/2026/11/Tatung_Einstein_TC-01_Hardware_Manual.pdf)

