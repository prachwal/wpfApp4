# Projekt: Nintendo Entertainment System / Famicom

## Cel i zakres

Wierna maszyna NES/Famicom, dokładna co do cyklu i bitu, na której działa cały katalog sprzętu i oprogramowania tej platformy. Maszyna ma służyć jak pozostałe w WpfApp4: do uruchamiania i debugowania prawdziwego oprogramowania oraz do wyłapywania błędów emulatora (zob. kartę pamięci „real-software-purpose"). Jest to projekt, nie opis działającej funkcji.

Obejmuje: taktowanie CPU/PPU/APU, PPU 2C02 i 2C07, APU wraz z DMA, magistralę z open bus, kartridże (iNES, NES 2.0, UNIF) i ich mappery, kontrolery i porty rozszerzeń, Famicom Disk System, NSF, odmiany sprzętu (PAL, Dendy, VS System, PlayChoice-10), moduł WPF, sterowanie przez MCP, zapisy stanu, debugger, testy i dokumentację.

Poza zakresem: dołączanie ROM-ów do repozytorium (zakaz, zob. kartę „roms-never-in-repo"), poprawki pod pojedyncze gry, filtr composite NTSC w pierwszym etapie, gra sieciowa, cheaty i przewijanie wstecz (nikt o nie nie prosił).

Anty-cele (porażka, nawet gdyby gry działały): PPU renderujące linia po linii „dla szybkości"; obejścia zależne od tytułu gry lub sumy kontrolnej ROM-u; nieudokumentowane skróty bez markera `perf-todo`/opisu w dokumentacji ograniczeń.

## Stan

Projekt. Aktualizacja 2026-12-11. Pierwszy etap jest w toku. Bieżące możliwości, znane ograniczenia i dostępne akcje MCP opisuje [dokumentacja NES](../nes.md).

## Decyzje użytkownika

- Dokładność co do cyklu i bitu; cel: wierna maszyna, na której działa wszystko (2026-12-11).
- Taktowanie wg podejścia A (cykl CPU z podziałem na fazy), z możliwością późniejszego przejścia na B (pełny zegar nadrzędny) (2026-12-11).
- Kolejność etapów (poniżej) przedstawiona użytkownikowi i przyjęta razem z podejściem A; w razie wątpliwości do potwierdzenia przy planie etapu 1.

## Podejścia rozważone

| Podejście | Dokładność | Koszt | Wynik |
|---|---|---|---|
| **A. Cykl CPU jako jednostka z fazami**: każdy dostęp CPU do magistrali jest cyklem, w którym PPU/APU przesuwają się o odpowiednią liczbę zegarów nadrzędnych przed dostępem i po nim | Dokładna dla wyścigów CPU–PPU (odczyt `$2002`, NMI, A12 w MMC3), jeśli fazy odczytu i zapisu są poprawne | Niski; pasuje do `Cpu6502` (wariant `Ricoh2A03`) i zasad gorącej pętli | **wybrane** |
| B. Pełny zegar nadrzędny: każdy układ liczy własny podział zegara 21,477 MHz | Najwyższa (fazy CPU/PPU, układy mapperów z własnym zegarem) | ok. 12 razy więcej przełączeń na cykl CPU | dalsza opcja, ten sam interfejs |
| C. Synchronizacja leniwa (CPU biegnie, PPU/APU doganiają przy dostępie do rejestru) | Najtrudniejsza do utrzymania dokładności | Najniższy | odrzucone |

## Architektura

Zależności tylko w dół (app → moduły → Abstractions → Emulation), zgodnie z [architecture.md](../../../architecture.md).

| Projekt | Zawartość |
|---|---|
| `WpfApp4.Emu.Devices.Nes` | PPU (`Ppu2C02`), APU (`Apu2A03`), kontrakty i implementacje mapperów, porty kontrolerów, układy rozszerzeń. Wspólne dla NES, Famicom, FDS, VS i PlayChoice. |
| `WpfApp4.Emu.Machines.Nes` | `NesBus`, `NesMachine`, profile, ładowanie kartridży, stan zapisu, zegar nadrzędny. |
| `WpfApp4.Modules.Nes` | Sesja, ViewModel, szablon XAML, zasoby `Strings*.resx`, rejestracja MCP. |
| `tests/Emulation/WpfApp4.Emu.Devices.Nes.Tests`, `...Machines.Nes.Tests`, `tests/Modules/WpfApp4.Modules.Nes.Tests` | Testy 1:1. |

Mappery mogą wylądować w osobnym projekcie, gdy będzie ich dużo (decyzja wykonawcy na etapie 2).

### Rdzeń CPU

`Cpu6502` z `Cpu6502Variant.Ricoh2A03` (`CpuVariants.Nes2A03` w `CycleExact/CpuVariant.cs`): brak BCD, rdzeń cykl po cyklu, linia `Rdy` do DMA. Ten sam rdzeń obsługuje C64; zmiany w nim muszą zachować wyniki testów C64. Wykonawca sprawdza w etapie 1: (1) że `Rdy` zatrzymuje CPU tylko w cyklach odczytu (zapisy trwają do trzech cykli, jak na sprzęcie), (2) zachowanie odpytywania IRQ/NMI opisane w [planie momentu próbkowania IRQ i NMI](../../plans/2026-12-10-cpu6510-interrupt-timing.md) (etapy 3–5 tego planu są niewykonane; NES wymaga m.in. opóźnienia odpytywania w rozgałęzieniach, przejęcia BRK/IRQ przez NMI).

### Taktowanie (podejście A)

- Zegar nadrzędny liczony liczbą całkowitą. Podziały: NTSC CPU /12, PPU /4 (3 kropki na cykl CPU); PAL CPU /16, PPU /5 (3,2 kropki: akumulator ułamkowy, bez `double`); Dendy CPU /15, PPU /5.
- `NesBus.Read/Write` wykonuje jeden cykl CPU: przesuwa PPU i APU do chwili dostępu, wykonuje dostęp, przesuwa resztę cyklu. Fazy odczytu i zapisu różnią się o kilka zegarów nadrzędnych (wartości wg nesdev i Mesena, do potwierdzenia testami `ppu_vbl_nmi`, `cpu_interrupts_v2`); są jednym zbiorem stałych w profilu.
- Układy implementują jeden interfejs `RunTo(masterClock)`. Podejście A wywołuje go co kropkę PPU; podejście B będzie go wywoływać co zegar nadrzędny bez zmian w układach.
- Wyrównanie CPU/PPU po włączeniu zasilania jest na sprzęcie losowe: profil ma jawną fazę początkową (domyślna stała dla powtarzalności testów, zmienialna).
- Stan po włączeniu: zachowanie rejestrów PPU w okresie ok. 29658 cykli CPU, RAM i paleta z deterministycznym ziarnem; reset (przycisk) rozróżniony od włączenia zasilania.

### Magistrala, DMA, open bus

- Pamięć CPU: 2 KiB RAM z mirrorami, rejestry PPU `$2000-$3FFF` (mirror co 8), APU i I/O `$4000-$401F`, przestrzeń kartridża `$4020-$FFFF`.
- Open bus CPU (zatrzask magistrali danych) i open bus PPU z zanikaniem; bity open bus przy odczycie `$4015`, `$4016/$4017`.
- OAM DMA (513/514 cykli zależnie od parzystości) i DMC DMA (cykle kradzione, atrapowe odczyty z efektami ubocznymi na `$2002`, `$2007`, `$4016/$4017`, interakcja z OAM DMA) przez `Rdy`.
- Linie przerwań: NMI (PPU, wykrywanie zbocza), IRQ jako suma APU (ramka, DMC) i mappera.

### PPU

Kropka po kropce: rejestry `v/t/x/w` z dokładnymi inkrementacjami, potok kafli tła i rejestry przesuwne, ocena sprite'ów ze znanym błędem flagi przepełnienia, sprite 0 hit, pominięcie kropki w nieparzystej klatce (NTSC), bufor odczytu `$2007`, lustra palety, skala szarości i emfaza, linia A12 do mappera. Wyjście: ramka 256×240 ARGB, współczynnik pikseli 8:7. Paleta NTSC generowana z modelu napięciowego albo z tabeli o znanym pochodzeniu (udokumentować źródło). Gorąca pętla bez alokacji: tabela akcji na kropkę na podstawie linii i kropki, brak LINQ i zdarzeń.

### APU

Dwa kanały pulse ze sweepem (różnica jedynki i dwójki w sweepie), trójkąt, szum, DMC z DMA, licznik ramki w trybach 4 i 5 kroków z opóźnieniem po zapisie `$4017`, nieliniowy mikser oraz wejście dźwięku rozszerzeń mapperów. Wyjście przez `IAudioStreamSource` (jak MegaDrive/Amiga), resampling z ograniczeniem pasma; bez alokacji w pętli.

### Mappery i kartridże

Kontrakt mappera (CPU read/write `$4020-$FFFF`; PPU read/write CHR i mapowanie nametable; powiadomienie o zmianie adresu PPU dla A12/MMC3 i podglądu pobrań MMC5; `Clock()` na cykl CPU tylko dla mapperów, które tego potrzebują; linia IRQ; miks dźwięku rozszerzeń; pamięć bateryjna; stan zapisu; konflikty magistrali wg płytki). Wybór po iNES mapper + submapper, nazwie płytki UNIF i bazie płytek (hash tylko do identyfikacji płytki, nie do poprawek). Formaty: iNES, NES 2.0 (submappery, rozmiary PRG-RAM/NVRAM, CHR-RAM, typ konsoli, region), UNIF, FDS (z nagłówkiem i bez), NSF. Pamięć bateryjna obok ROM-u jak w MegaDrive: `MediaLocks`, `MediaFileVersion`, zapis do `.conflict-*`, nigdy nadpisanie zmienionego z zewnątrz pliku.

### Kontrolery i porty

Pad standardowy z rejestrem przesuwnym 4021 (strobe, zachowanie po 8 odczytach, bity open bus), pad Famicom na `$4016/$4017`, port rozszerzeń Famicom, Four Score, Zapper (czujnik światła odczytuje jasność ramki w kropce, na której jest PPU), Power Pad, Arkanoid, klawiatura Family BASIC, mysz. Zgodnie z regułą wierności sprzętowej: zachowanie wg oryginału, każdy kruczek pokryty testem, źródło w komentarzu.

### Moduł, MCP, dokumentacja

- Identyfikator maszyny `nes`; profile `nes-ntsc`, `nes-pal`, `famicom-ntsc`, `dendy`, później `famicom-disk`, `vs-system`, `playchoice-10`. Nowe profile i ID muszą pasować do `EmulationChecklistTests`.
- Media: `.nes`, `.unf`/`.unif`, `.fds`, `.nsf` przez `emulator_media` (`cartridge_insert`/`cartridge_eject`, dysk FDS jako nośnik zapisywalny).
- Wyświetlanie `IMachineFrameDisplay`, dźwięk, zapisy stanu, wspólny debugger 6502 oraz podglądy PPU (nametable, pattern table, paleta, OAM) osiągalne i obserwowalne przez MCP (`emulator_control` `debug_*`), z kontraktem w `EmulatorExtensionContracts.cs`.
- Rejestracja modułu w `appsettings.json` (`App:Modules`), pozycja nawigacji, napisy PL/EN w `Strings*.resx`.
- Dokumentacja w tej samej zmianie co kod: `docs/emulation/nes/nes.md`, `machine-capabilities-checklist.json` (skrypt `scripts/emulation-checklist.ps1`), tabela w `machines-roadmap.md`, `mcp-coverage.md`, `architecture.md`, wpis w `docs/README.md`.

## Etapy

Każdy etap ma własny plan i własne kryteria ukończenia; ten dokument ustala kierunek.

1. **Rdzeń.** 2A03 + 2C02/2C07 kropka po kropce, APU z DMC i OAM DMA, magistrala i open bus, iNES/NES 2.0, mappery NROM, UxROM, CNROM, AxROM, pad standardowy, moduł, MCP, zapisy stanu, dokumentacja. Weryfikacja: `nestest` (headless, porównanie z logiem), zestawy blargg dla CPU/PPU/APU, AccuracyCoin jako tablica wyników.
2. **Mappery główne.** MMC1, MMC2/4, MMC3 (filtr A12, IRQ), MMC5, VRC2/4/6/7, FME-7 (Sunsoft 5B), Namco 163/129, z ich dźwiękiem; konflikty magistrali; UNIF.
3. **Pozostały sprzęt.** Famicom Disk System z RP2C33 i jego dźwiękiem, Dendy, VS System, PlayChoice-10, Zapper, Power Pad, Four Score, klawiatura Family BASIC, NSF.
4. **Reszta mapperów** wg listy iNES, w kolejności rozpowszechnienia.

## Weryfikacja i wydajność

- Testy jednostkowe dla każdej osobliwości (wyścig `$2002`, pominięcie kropki, błąd przepełnienia sprite'ów, kradzież cykli DMC, open bus, sweep pulse, licznik ramki).
- Programy testowe (nestest, blargg, AccuracyCoin) są lokalne i poza repo. Pobranie ich z sieci wymaga zgody użytkownika. Prawdziwe gry służą tylko do wyłapywania błędów emulatora i leżą poza repo.
- Test wydajności tego samego rodzaju co `Cpu6502PerformanceTests` / `C64PerformanceBenchmarkTests` (Release, najlepszy z kilku przebiegów, 0 B alokacji w pętli, wyniki w komunikacie commita). Każdy marker `perf-reviewed YYYY-MM-DD` zgodnie z zasadami projektu.
- Funkcje wyłączone domyślnie (dźwięk rozszerzeń, debugger, podglądy) nie mogą mierzalnie kosztować w stanie wyłączonym.

## Pozostawione wykonawcy

Nazwy typów i plików, podział mapperów na projekty, dokładne stałe faz odczytu/zapisu (do ustalenia testami), wybór źródła palety, układ strony modułu, kolejność mapperów w etapie 4.

## Powiązane materiały

- [Plan momentu próbkowania IRQ i NMI w CPU 6502/6510](../../plans/2026-12-10-cpu6510-interrupt-timing.md)
- [Mega Drive](../../megadrive.md): wzór modułu konsoli, pamięci bateryjnej i zapisu stanu
- [Deklaratywne rozszerzenia](../../specs/2026-12-02-declarative-extensions-design.md)
- [Roadmapa maszyn](../../machines-roadmap.md)
