# MTX HDX — diagnostyka materiałów i transportu

Narzędzia służą do lokalnej analizy materiałów z §8.8. Nie zawierają ROM-ów ani obrazów systemowych. Pochodzenie i uprawnienia do użycia materiału należy ustalić przed uruchomieniem.

## Uruchomienie

Utwórz nowy katalog roboczy poleceniem `python scripts/material-manifest.py init <katalog>`. Polecenia odmawiają nadpisania istniejących wyników.

```text
python scripts/mtx-hdx-diagnose.py inspect FDX54SYS.zip <katalog> scan --disassemble
python scripts/mtx-hdx-diagnose.py extract FDX54SYS.zip <katalog>
python scripts/mtx-hdx-diagnose.py extract-disk system.imd <katalog> system --diskdef memotech-type07
python scripts/mtx-hdx-diagnose.py fixture <katalog> test.raw --blocks 4096 --block-size 256
python scripts/mtx-hdx-diagnose.py vectors <katalog> sasi.json
python scripts/check-mtx-hdx-sasi-csharp.py
python scripts/test_mtx_hdx_diagnostics.py
```

Opcja `--disassemble` wymaga SDK .NET 10 i zbudowanego projektu `src/Emulation/WpfApp4.Emu.Cpu.Z80`. Korzysta z repozytoryjnego deasemblera. Analiza śledzi bezpośrednie skoki i wywołania. Wywołania zewnętrzne, skoki pośrednie i port C wymagają osobnego śladu wykonania. Pozycje znalezione przez skan bajtowy mogą należeć do danych lub operandów. Adres `0100h` dla COM wynika z konwencji CP/M.

Opcje `--dph-address` i `--dpb-address` pozwalają odczytać znane adresy z HEX. Wartość DPB w DPH może być ustawiana dopiero przy rozruchu. `--tracks` sprawdza pojemność w ścieżkach logicznych CP/M. DPB opisuje rekordy logiczne i bloki alokacji, więc nie ustala rozmiaru fizycznego bloku SASI.

Ekstrakcja ZIP odrzuca m.in. niebezpieczne ścieżki, dowiązania, duplikaty i nadmierne rozmiary. Ekstrakcja ImageDisk wymaga pełnych, nieuszkodzonych sektorów i jawnej definicji dysku. Pliki CP/M zachowują dopełnienie do 128 bajtów. Wyodrębnione pliki i obrazy syntetyczne mają manifesty pochodzenia. Raport analizy zawiera hashe wejść. Obrazy syntetyczne są oznaczone jako takie i nie stanowią obrazu oryginalnego HDX.

## Wyniki lokalne

W lokalnym `FDX54SYS.zip` rozpoznano 17-elementową tablicę skoków BIOS w `CBIOS.HEX` pod `D100h`. `FORMAT.COM` ma 1920 bajtów i SHA-256 `BB7DCE752691091BA474E6A4ABC8B8BA24B23ED9187085B0C06AEFB969758C4C`. Taki sam plik odczytano z lokalnego obrazu `Dave07Sys_imd.zip`. Z obrazu typu 07 odczytano 45 plików CP/M, a z obrazu typu 03 pięć. Definicje dysków pochodzą z cpmtools. Są to geometrie dyskietek i nie określają geometrii HDX.

Cele tablicy obejmują `SELDSK=D411h`, `SETTRK=D3F9h`, `SETSEC=D401h`, `SETDMA=D409h`, `READ=D452h`, `WRITE=D466h`. Są to adresy z HEX. Źródło `CBIOS.ASM` inicjalizuje struktury dysku w czasie działania. Adresy z listingu zależą od konfiguracji rozmiaru systemu; nie potwierdzono identyczności tego buildu z HEX. Sam plik HEX i dostępny listing nie potwierdzają geometrii dysku twardego ani mapowania bloków. Nie ustalono tożsamości sterownika HDX.

W `FORMAT.COM` skan znalazł 12 kandydatów I/O w okolicy `0411h–0472h`. Analiza bezpośredniego przepływu od `0100h` znalazła 72 instrukcje i wyjścia poza plik, w tym `FFF0h`. Kod po wyjściu do BIOS i dynamiczne ścieżki wymagają śladu wykonania. Nie wykazano, że wszystkie kandydaty są osiągalne.

Wektory SASI sprawdzają 13 przypadków bieżącego lokalnego transportu 256-bajtowego, w tym odczyt, zapis, błędy zakresu, ochronę zapisu, reset i odtworzenie stanu. Nie potwierdzają zachowania fizycznego kontrolera. Pozostałe rozmiary obrazów są danymi diagnostycznymi, a nie deklaracją obsługi transportu.

## Próba MCP

`scripts/check-mtx-hdx-format-mcp.py --rom <lokalny-ROM-FDX> --disk <lokalny-typ-07> --output <nowy-raport>` uruchamia kopię aplikacji z kopią dyskietki i syntetycznym dyskiem 4096 × 256 B. Odmawia uruchomienia przy zajętym porcie MCP. Raport zawiera ekrany i hashe wejść, bez treści ROM-u. Opcjonalne `--command FORMAT` pomija wpisywanie dwukropka. Gdy akord nie wpisze oczekiwanego polecenia, skrypt zapisuje ekran i zgłasza błąd bez wysłania Enter.

W izolowanej próbie system osiągnął `A>` po wyborze typu 07. `FORMAT` bez argumentu zwrócił `Command or System error - no action taken`. Próba `FORMAT C:` nie uzyskała poprawnego dwukropka przez fizyczny akord MCP, więc nie potwierdzono uruchomienia formatowania. MCP udostępnia ekran, lecz nie ślad portów 20h/22h/24h. Fazy wyboru, BSY/REQ, CDB, danych, statusu, komunikatu, timeout i resetu dla oryginalnego formatera pozostają niezweryfikowane. Próba nie dowodzi mapowania C: na HDX.

## Źródła

- [cpmtools — definicje dysków](https://github.com/lipro-cpm4l/cpmtools/blob/cpm4l/cpmtools-2.21/diskdefs)
- [CP/M 2.2 Alteration Guide](https://www.cpm.z80.de/manuals/cpm22-m.pdf#page=221) — DPB i struktury BIOS.
- [Xebec S1410](https://bitsavers.trailing-edge.com/pdf/xebec/Xebec_S1410/104524C_S1410Man_Aug83.pdf) — odniesienie dla lokalnego transportu; model kontrolera HDX pozostaje niepotwierdzony.
