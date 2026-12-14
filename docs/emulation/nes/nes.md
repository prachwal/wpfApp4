# Nintendo Entertainment System

## Cel i zakres

Opis bieżącej obsługi konsoli NES w WpfApp4. Zakres kodu obejmuje profile NTSC i PAL, kartridże, dwa standardowe pady oraz obraz, dźwięk i debugger we wspólnym widoku maszyny.

## Stan

Obowiązuje dla bieżącej implementacji. Prace nad pierwszym etapem trwają. Kryteria zgodności sprzętowej i odbioru opisuje [plan rdzenia](plans/2026-12-11-nes-etap1-rdzen-plan.md).

## Zachowanie

- **CPU, PPU i DMA.** Maszyna używa wariantu Ricoh 2A03 rdzenia 6502 bez arytmetyki BCD. Magistrala przesuwa zegar urządzeń podczas dostępu CPU, obsługuje otwartą magistralę oraz transfery OAM i DMC DMA. PPU renderuje tło i sprite’y po kropce do bufora 256 × 240. Paleta jest przybliżeniem sygnału NTSC, obliczanym z modelu napięć na podstawie opisów NESdev. [Maszyna](../../../src/Emulation/WpfApp4.Emu.Machines.Nes/NesMachine.cs), [model palety](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/NesPalette.cs).
- **Dźwięk.** APU ma dwa kanały impulsowe, trójkąt, szum i DMC. Mikser i resampling dają PCM mono 44,1 kHz. Sesja przekazuje próbki do WinMM i rejestratora WAV. [APU](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/Apu2A03.cs), [resampling](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/NesAudioResampler.cs).
- **Kartridże.** Plik `.nes` może mieć nagłówek iNES albo NES 2.0. Dostępne mappery: 0 (NROM, także 48 KiB „NROM-368”), 1 (MMC1), 2 (UxROM), 3 (CNROM), 4 (MMC3), 5 (MMC5), 7 (AxROM), 9 (MMC2), 10 (MMC4), 11 (Color Dreams), 19 (Namco 163), 21, 22, 23 i 25 (VRC2/VRC4), 24 i 26 (VRC6), 28 (Action 53), 34 (BNROM i NINA-001), 69 (FME-7 z dźwiękiem 5B) i 85 (VRC7). ROM jest otwierany tylko do odczytu. Próba wczytania nieobsługiwanego obrazu pozostawia poprzedni kartridż w sesji. [Parser](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/NesCartridge.cs), [fabryka](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/NesMapperFactory.cs), [płytki](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/Mappers/).
- **Pamięć bateryjna.** Zapis PRG-RAM trafia do `.sav` obok ROM-u po około dwóch sekundach od ostatniego zapisu, przy wysunięciu, cyklu zasilania lub zwolnieniu sesji. Sesja dopuszcza jedną maszynę zapisującą ten plik i ładuje go wyłącznie przy zgodnym rozmiarze. Po zmianie pliku poza aplikacją zapis trafia do kopii `.conflict-*`, a użytkownik dostaje jej nazwę. [Plik baterii](../../../src/Emulation/WpfApp4.Emu.Machines.Nes/NesBatteryFile.cs), [sesja](../../../src/Modules/WpfApp4.Modules.Nes/Services/NesEmulatorSession.cs).

| Profil | Linie ramki | Podział zegara CPU / PPU | Faza odczytu / zapisu w taktach zegara nadrzędnego |
|---|---:|---|---|
| `nes-ntsc` | 262 | /12, /4 | 9, 11 |
| `nes-pal` | 312 | /16, /5 | 12, 15 |

Czasy profilu PAL przeskalowano z NTSC. [Definicje profili i faz](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/NesRegionTiming.cs).

## Obsługa i ograniczenia

1. Na stronie Start dodaj **Nintendo Entertainment System** i otwórz jego widok.
2. Wybierz profil. W panelu kartridża wskaż lokalny plik `.nes` i włącz zasilanie.
3. Po otwarciu widoku fokus trafia na ekran emulatora. Strzałki, Z, X, Enter i Shift sterują pierwszym padem. Z to A, X to B, Enter to Start, a Shift to Select. W `nestest.nes` wciśnij Start, aby uruchomić test z menu ROM-u. Jeśli fokus przejdzie na inny element, kliknij ekran, aby przywrócić sterowanie.

Migawki `.nesstate` i szybki zapis F5/F9 wymagają tego samego wsuniętego ROM-u, zgodnego według SHA-256. Plik stanu zawiera stan urządzeń i pamięci, bez obrazu ROM-u. [Sesja i odtwarzanie stanu](../../../src/Modules/WpfApp4.Modules.Nes/Services/NesEmulatorSession.cs).

- Obsługa ogranicza się do wymienionych mapperów i standardowych padów. MMC6, mapper 210, UNIF, Famicom Disk System, NSF i pozostałe odmiany konsoli należą do dalszych etapów. Pierwszym padem można sterować klawiaturą albo fizycznym kontrolerem XInput z aktywnego slotu w ustawieniach; mapowanie z profilu „NES / Famicom Controller” określa kierunki i przyciski. Oba porty można też sterować przez MCP.
- **Ograniczenia płytek.** VRC7 nie gra dźwięku FM. Poziomy dźwięku rozszerzeń (MMC5, VRC6, 5B, N163) względem APU to przybliżenia, nie pomiary. MMC5 zna numer linii od PPU zamiast wykrywać go z odczytów, a podział ekranu liczy kolumny z kolejności pobrań. MMC3 ma licznik rewizji B (rewizja A: NES 2.0 submapper 4). Dla VRC2, VRC4, VRC7, N163 i MMC5 nie ma lokalnego ROM-u z automatycznym werdyktem: sprawdzają je testy jednostkowe na obrazach syntetycznych.
- PPU nie odwzorowuje kilku zachowań OAM przy włączaniu renderowania w trakcie linii, odświeżania OAM, opóźnienia kopiowania adresu `t` do `v` po zapisie do `$2006` ani zamiany bitów czerwonej i zielonej emfazy w PAL. [PPU](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/Ppu2C02.cs).
- Główny debugger ma 16-bitową przestrzeń adresową CPU i używa odczytu bez skutków ubocznych. MCP udostępnia stan PPU oraz kopie palety, OAM, 4 KiB logicznej przestrzeni nametable i 8 KiB pattern table. Tablice są zwracane jako base64, nie jako renderowane podglądy graficzne.

## MCP

Narzędzia poniżej są zdefiniowane w schemacie [serwera runtime](../../../src/WpfApp4/Services/Mcp/McpServerHostedService.cs).

| Zadanie | Narzędzie i akcje |
|---|---|
| Dodaj i otwórz konsolę | `machines_control` → `add` z `type: "nes"`, potem `open` z ID zwróconym przez serwer. |
| Włóż lub wysuń obraz | `emulator_media` → `cartridge_insert` z bezwzględnym `filePath`, lub `cartridge_eject`; użyj `machineId` danej kopii. |
| Steruj maszyną i zrób zrzut | `emulator_control` → `power_on`, `power_off`, `start`, `stop`, `reset`, `select_profile`, `screenshot`, `wav_start`, `wav_stop`, `quicksave`, `quickload`, `save_state`, `load_state`. |
| Przytrzymaj lub zwolnij pad | `emulator_control` → `nes_set_buttons` z `port` 1 lub 2 i `nesButtons`, np. `["Start"]` albo puste `[]`. `set_joystick` mapuje kierunki i `fire` na kierunki i A. Sterowanie wymaga włączonego `AllowInputSimulation`. |
| Odczytaj pamięć PPU | `emulator_control` → `nes_ppu_palette`, `nes_ppu_oam`, `nes_ppu_nametables`, `nes_ppu_patterns`; pole `nesPpuData` jest base64, odpowiednio 32, 256, 4096 lub 8192 bajtów. Odczyt nie przesuwa zegara PPU. |
| Odczytaj stan PPU lub diagnozuj CPU | `emulator_control` → `nes_ppu_state` zwraca `nesPpuState` (m.in. linia, kropka, licznik klatek, adresy VRAM i sygnał NMI). `debug_*` udostępnia rejestry CPU, deasemblację, odczyt pamięci i punkty przerwania. |

## Weryfikacja ROM

Test `Nestest_Automation_Matches_Log` porównuje 8991 instrukcji i licznik cykli z `nestest.log`, startując od `$C000`. To odrębna próba od uruchomienia ROM-u w oknie i naciśnięcia Start. Testy ROM używają `NESREF_DIR`; domyślnie jest to lokalny katalog `_nesref` ze strukturą wskazaną w [planie](plans/2026-12-11-nes-etap1-rdzen-plan.md). Brak pliku referencyjnego pomija odpowiadający mu test. [Testy maszyny i ROM](../../../tests/Emulation/WpfApp4.Emu.Machines.Nes.Tests/).

Pełny projekt testów maszyny NES uruchomiono na lokalnych obrazach z `roms/nes`: **239 zaliczonych, 15 pominiętych, 0 niezaliczonych**, w tym Holy Mapperel z kodem `0000` dla mapperów 0, 1, 2, 3, 4, 7, 9, 10, 11, 28, 34 i 69, `vrc6test` dla 24 i 26 oraz ROM-y MMC3 i MMC1 ([testy płytek](../../../tests/Emulation/WpfApp4.Emu.Machines.Nes.Tests/MapperRomTests.cs)). Pominięcia wynikają z udokumentowanych ograniczeń ROM-ów albo prób wymagających odsłuchu. Osobne wybrane zestawy ROM (CPU, PPU/VBlank, sprite, APU, DMA i runner blargg) zakończyły się wcześniej wynikiem **121 zaliczonych, 16 pominiętych, 0 niezaliczonych**.

Oficjalny ROM [AccuracyCoin](https://github.com/100thCoin/AccuracyCoin) uruchamia 147 testów PPU, CPU i APU na NTSC. Po poprawce przekazującej do CPU informację o DMA/RDY przebieg Release zakończył się po 62 sekundach emulowanych: **119 zaliczonych, 28 niezaliczonych, 0 nierozstrzygniętych**. Po korekcie fazy próbkowania kontrolera i poprawce PPU wynik wynosi **122 zaliczone, 25 niezaliczonych, 0 nierozstrzygniętych**. Dodatkowe próbkowanie linii IRQ/NMI w każdym cyklu zatrzymania RDY nie zmieniło wyniku. Pięć testów niestabilnych zapisów przeszło, ponieważ DMC DMA w odpowiednim cyklu wyłącza maskowanie tych zapisów na RP2A03G. Test `ControllerStrobing` przechodzi po odwzorowaniu próbkowania wyjścia `$4016` względem fazy APU; ROM weryfikuje zapis `DEC $4016` w cyklach GET i PUT. `Scanline0Sprites` przechodzi jako wariant 2: PPU zachowuje poprzednią zawartość wtórnego OAM, gdy wygaszenie obejmuje okres jego czyszczenia w linii przygotowawczej, i pobiera ją dla linii 0. To poprawka tego przypadku, a nie pełny model przesuwników sprite’ów. Test automatyczny sprawdza zakończenie ROM-u oraz zgodność licznika w RAM z tabelą wyników, ale nie nakłada progu zaliczenia. Pozostałe niezaliczone przypadki:

- CPU: `IFlagLatency`, `NmiAndBrk`, `NmiAndIrq` (timing przerwań); `InternalDataBus` (magistrala wewnętrzna).
- DMA i APU: `DMABusConflict`, `ExplicitDMAAbort`, `ImplicitDMAAbort`; `FrameCounterIRQ`, `FrameCounter4Step`, `FrameCounter5Step`, `DeltaModulationChannel`, `APURegActivation`.
- PPU sprite/OAM: `2002FlagClearTiming`, `ArbitrarySpriteZero`, `MisalignedOAM_Behavior`, `OAM_Corruption`.
- Rejestry PPU: `Address2004_Behavior`, `2004_Stress`, `2007_Stress`.
- Przesunięcia, adresowanie i OAM w zaawansowanych przypadkach PPU: `StaleBGShiftRegisters`, `ALERead`, `HybridAddresses`, `StaleSpriteShiftRegs`, `FrozenOAM2Inc`, `MisalignedOAM2Addr`.

Te czerwone przypadki wymagają dalszej pracy nad zgodnością cyklową wymienionych bloków; sam raport nie rozstrzyga jeszcze przyczyny implementacyjnej każdego pojedynczego kodu błędu. Surowe wyniki znajdują się w `AccuracyCoin.results.txt` obok wyników Release w katalogu `bin/Release/net10.0` projektu testowego. Ta próba potwierdza pełne wykonanie zestawu, nie zgodność sprzętową tych 25 przypadków.

Benchmark Release (`NesPerformanceBenchmarkTests`, najlepszy z pięciu przebiegów, 120 klatek): CPU/PPU/magistrala 765 FPS, renderowanie tła 366 FPS, tło i 64 sprite’y 339 FPS. `StepFrame` z wyjściem audio: 258 FPS, bez sinka audio: 277 FPS. Wszystkie cztery ścieżki zmierzyły **0 B alokacji** na wątku emulacji. Dla tła i 64 sprite’ów ta sama metoda dała 2,983 → 2,987 ms/klatkę przed poprawką PPU i po niej, przy 0 B alokacji. Po dodaniu płytek (2026-12-12, najlepszy z dwóch uruchomień przed → po): tło i 64 sprite’y 3,063 → 2,917 ms/klatkę, tło 2,636 → 2,644, CPU/PPU/magistrala 1,317 → 1,334, `StepFrame` z audio 3,776 → 3,740; 0 B alokacji. Różnice mieszczą się w szumie pomiaru. Pojedyncze ROM-y na nowych płytkach: od 1,8 do 4,5 ms/klatkę (budżet NTSC 16,6 ms).

| Zestaw | Jawne pominięcia w kodzie testów |
|---|---|
| `instr_test-v5` | `03-immediate.nes`: nielegalny opcode `$AB` ma inną semantykę niż model CPU. |
| `cpu_interrupts_v2` | `2-nmi_and_brk.nes`, `3-nmi_and_irq.nes`, `4-irq_and_dma.nes`: okno przejęcia wektora przez NMI i moment przyjęcia IRQ przy DMA. |
| `dmc_dma_during_read4` | `double_2007_read.nes`: model PPU zwraca inną sekwencję przy dwóch kolejnych odczytach PPUDATA. |
| `blargg_ppu_tests_2005.09.15b` | `sprite_ram.nes` ma wpis o zależności od OAM DMA, który wymaga ponownego sprawdzenia po dodaniu DMA. |
| `mmc3_test_2` | `4-scanline_timing` kończy się błędem #3 (IRQ linii 0 przy `$2000=$08` o ułamek za późno); `mmc3_irq_tests/4.Scanline_timing` przechodzi. `6-MMC3_alt`, `mmc3_test/6-MMC6` i `mmc3_irq_tests/5.MMC3_rev_A` dotyczą innych układów i nie są uruchamiane. |
| `apu_mixer` i `dmc_tests` | Po cztery ROM-y z oceną odsłuchową, bez automatycznego werdyktu. |

Weryfikacja projektów NES z 2026-12-14: `Devices.Nes.Tests` **267 zaliczonych, 0 pominiętych, 0 niezaliczonych**; `Machines.Nes.Tests` **68 zaliczonych, 139 pominiętych, 0 niezaliczonych**; `Modules.Nes.Tests` **9 zaliczonych, 0 pominiętych, 0 niezaliczonych**. Wszystkie trzy polecenia `dotnet test` zbudowały projekty produkcyjne i testowe bez ostrzeżeń i błędów. Pominięte testy maszyny zależą głównie od zewnętrznych ROM-ów, których brak powoduje jawne pominięcie; nie są zaliczone jako testy zgodności.

## Powiązane materiały

- [Plan pierwszego etapu](plans/2026-12-11-nes-etap1-rdzen-plan.md) i [projekt sprzętu NES/Famicom](specs/2026-12-11-nes-design.md)
- [Roadmapa maszyn](../machines-roadmap.md), [checklista możliwości](../machine-capabilities-checklist.json) i [macierz MCP](../../mcp-coverage.md)
