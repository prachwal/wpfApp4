# Einstein — rozruch dysku

## Stan

Zweryfikowano mapę portów MAME, wybór napędu i strony oraz odczyt sektorów o identyfikatorach zapisanych w DSK. Przez MCP uruchomiono system z obrazu PD 193, wyświetlono katalog i uruchomiono `MUSIC`. Po resecie MOS odczytał sektor `0927` do RAM, a dla `FF27` wyświetlił `Disc: No Sector!`. Dysk został wysunięty.

## Zakres

Wspólny model WD1793 z obsługą statusu WD1770; porty według mapy magistrali projektu, DSK tylko odczyt. Stan rozkręcenia silnika jest przybliżony. TC-01 ma napęd 3 calowy.

## Pliki i implementacja

Obszar zmian: EinsteinBus.cs; Modules.Einstein.

MAME `src/mame/tatung/einstein.cpp` jest odniesieniem dla mapy I/O i linii FDC. Lokalny `EinsteinBus.In/Out` mapuje 0x18–1B na WD1793 i 0x23 na wybór napędu, strony i silnika. `CpcDskDiskImage` adaptuje sektory DSK.

- [x] Porównać dekoder 0x23 i porty lustrzane FDC z MAME. Sprawdzić `InsertDisk` i `CpcDskDiskImage.ReadSector` dla numeracji sektorów. Test obejmuje identyfikatory C1/C2 i brak C3. MAME używa WD1770, lokalny model WD1793.
- [x] Uruchomić system z kompatybilnym DSK i poprawić mapowanie klawiatury, PSG oraz status kontrolera. Testy lokalne sprawdzają DRQ, INTRQ i wybór strony.
- [x] MCP: rozruch, katalog, wczytanie programu, brak sektora i wysunięcie dysku.

## Odbiór

- [x] MCP: uruchomienie MOS, odczyt katalogu i programu; test nieobecnego sektora.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp)
- [Dokumentacja sprzętowa](https://markfixesstuff.com/wp-content/uploads/2026/11/Tatung_Einstein_TC-01_Hardware_Manual.pdf)
- [Dysk public domain PD 193](https://www.tatungbytes.co.uk/downloads/public-domain-disk-193)

