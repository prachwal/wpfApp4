# Etap 0: Architektura i przebudowa istniejących dem

## Cel i zakres

Podniesienie istniejących dem w [WpfApp4.Emu.ChipDemos](../../../../src/Emulation/WpfApp4.Emu.ChipDemos/WpfApp4.Emu.ChipDemos.csproj) do jednolitego standardu pokrywającego kluczowe obszary sprzętowe (scenariusze, rejestry, zdarzenia, ramki/audio, `RunChecks`).

## Stan

plan. Aktualizacja: 2026-12-10.

## Zadania wspólne (infrastruktura)

- [x] **C0.1 Przegląd `RegisterTesterDemo` i `ChipCatalog`:**
  - Wyodrębnić z [ChipCatalog.cs](../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Tools/ChipCatalog.cs) układy, które mają już pełne demo dedykowane, albo dodać obsługę szyn 16-bitowych big-endian (dla układów 68000).
  - Upewnić się, że każdy wpis w `ChipCatalog` ma spójne `RegisterAccess` (`ReadOnly`, `WriteOnly`, `Strobe`, `ReadWrite`) i nie maskuje błędów zapisu.
- [x] **C0.2 Wspólne narzędzia analizy audio i ramek:**
  - Rozbudować [AudioAnalysis.cs](../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Analysis/AudioAnalysis.cs) o pomiar pasma / stosunku tłumienia filtra (używane przez SID, Paula, POKEY, Sound Blaster) oraz detekcję ciszy i przesteru.
  - Dodać w testach zbiorczych `ChipDemoFamilyTests` sprawdzenie, że każde demo z `DemoCapabilities.Registers` zwraca niepustą listę rejestrów, a każde demo z `DemoCapabilities.Frame` zachowuje proporcje 4:3.

## Przebudowa istniejących dem

### Atari 800 ([AtariChipDemo.cs](../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariChipDemo.cs), [AtariAnticDemo.cs](../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariAnticDemo.cs))

- [x] **C0.3 Zastąpienie zaślepki `AtariChipDemo("gtia")` pełnym demem graficznym GTIA:**
  - Pokrycie priorytetów `PRIOR` (playfield vs P/M graphics, piąty gracz), trybów GTIA 9/10/11 (16 odcieni, 9 kolorów, 16 barw), pozycji i szerokości graczy/pocisków (`HPOSP0..3`, `SIZEP0..3`) oraz kolizji (`M0PF..P3PL` i `HITCLR`).
  - `DemoCapabilities.Frame | Registers | Events` oraz `RunChecks` dla kolizji i trybów GTIA.
  - Stan: demo `atari.gtia` ma scenariusze `basic`, `modes`, `pm`, `collision`, `priority` (`AtariGtiaPlayerMissile`), przełącznik graczy i pocisków w ramce oraz rejestry kolizji. Tryby 9/10/11 dostają punkty hires jak z ANTIC trybu F i dają dokładnie 16 jasności, 9 kolorów i 16 barw; poprawiono paletę NTSC (krok odcienia 26,8° wg atari800, odcienie 1 i 15 były identyczne) i 16 poziomów szarości w trybie 9.
- [x] **C0.4 Rozbudowa `AtariChipDemo("pokey")` i `AtariPokeyAudioDemo`:**
  - Połączenie lub uzupełnienie o timery POKEY (`AUDF1..4` z taktowaniem 64 kHz / 15 kHz / 1,79 MHz), łączeniem kanałów 16-bitowych (`AUDCTL`), filtrami górnoprzepustowymi, generatorem `RANDOM` i przerwaniami `IRQST`/`IRQEN`.
  - Stan: nowe `AtariPokeyTimersDemo` (`atari.pokey.timers`) z scenariuszami `timers`, `link16`, `highpass`, `random`, `irq`; okresy sprawdzane co do cyklu. Filtr górnoprzepustowy jest sprawdzany tylko jako zmiana przebiegu (bez pomiaru pasma).
- [x] **C0.5 Uzupełnienie `AtariAnticDemo`:**
  - Dodanie scenariusza przewijania precyzyjnego (`HSCROL`/`VSCROL`), przerwania DLI (`NMIEN` bit 7 + `WSYNC`) i przełącznika `CHACTL` (inwersja/odbicie).
  - Stan: `AtariAnticDemo` ma scenariusze `modes`, `hscrol`, `vscrol`, `chactl`, `dli` (`AtariAnticScenes`) oraz parametry w ramce na żywo; DLI zmienia kolor tła w połowie ekranu i zapisuje zdarzenie.

### Commodore: VIC-II, SID, CIA, VIA, PIA

- [x] **C0.6 Przebudowa `VicIIDemos.cs`:**
  - W `VicIIRasterDemo`: stabilny podział ekranu (raster IRQ + zmiana trybu/koloru ramki w locie) i sprawdzenie licznika rastra PAL vs NTSC.
  - W `VicIISpritesDemo`: kolizje sprite–sprite (`$D01E`) i sprite–tło (`$D01F`), rozszerzenie X/Y (`$D01D`/`$D017`), tryb multicolor sprite'ów (`$D01C`) i priorytet za tłem (`$D01B`).
  - Stan: kolizje, rozszerzenia, multicolor i `$D01B` były już sprawdzane. Doszły: licznik rastra NTSC (263 × 65), podział ekranu przez raster IRQ (tryb bitmapy od linii 120), priorytet `$D01B` per sprite (z pierwszeństwem niższego numeru) i kolizja `$D01F` w tle multicolor (pary 00/01 = tło, 10/11 = pierwszy plan).
- [x] **C0.7 Przebudowa `SidVoicesDemo.cs` i `SidAdvancedDemos.cs`:**
  - Weryfikacja łączenia przebiegów (np. trójkąt + prostokąt), modulacji pierścieniowej (`RING`) i synchronizacji (`SYNC`) w `RunChecks`.
  - Scenariusz porównujący filtr 6581 vs 8580 (LP/BP/HP) i odczyt rejestrów `ENV3`/`OSC3` (`$1B`, `$1C`).
  - Stan: `SYNC`, `RING`, `OSC3`/`ENV3` (`$1B`/`$1C`), 3OFF i filtry LP/HP były już sprawdzane. Doszły: łączenie przebiegów (trójkąt+piła, trójkąt+prostokąt, piła+prostokąt, wszystkie trzy: tablice `SidCombinedWaveforms` dopasowane do próbek prawdziwych układów 6581 i 8580; demo sprawdza cechy zmierzone, np. 6581 jest prawie cichy, a prostokąt z trójkątem lub piłą nie ustawia bitów poza iloczynem; przebiegi z szumem nadal jako iloczyn), nowe wybory przebiegu w demie, scenariusze filtra `lphp`/`bp`/`models` (pasmo BP wokół fc, ta sama wartość FC w 6581 i 8580 daje różne tłumienie 5 kHz).
- [x] **C0.8 Przebudowa `Cia6526Demos.cs`, `Via6522TimersDemo.cs`, `Pia6820ControlLinesDemo.cs`, `Ppi8255PortsDemo.cs`:**
  - `Cia6526`: dodanie testu alarmu TOD (`TOD` == `ALARM` -> `ICR` bit 2), trybu `CNT` oraz sprawdzenia wyjść `PB6`/`PB7`.
  - `Via6522`: tryby `T1` one-shot vs free-run na `PB7`, rejestr przesuwny `SR` pod zegarem `T2` i przerwanie `CA1`/`CB1`.
  - `Pia6820` i `Ppi8255`: scenariusze trybu 1 (strobowane wejście/wyjście z `ACK`/`OBF`/`IBF`) oraz `BSR` (ustawianie/zerowanie bitów portu C).
  - Stan: CIA miała już alarm TOD, CNT i PB6; doszedł scenariusz `pb7` (timer B, impuls i toggle, PB6 nietknięty). VIA miała one-shot/free-run i PB7 free-run; doszły `t1pb7once`, `sr` (SR pod T2: bity 0xA5 MSB-first na CB2, IFR2 po 8 bitach) i `ca1cb1` (aktywne zbocze z PCR, kasowanie przez ORA/ORB). PIA: doszedł `cb1` (flaga i IRQB, kasowanie odczytem PRB). PPI miał już tryb 1 (STB/IBF, OBF/ACK), tryb 2 i BSR, więc bez zmian (PIA 6820 nie ma trybu 1 ani BSR, to cechy 8255).

### PSG / AY ([AyDemos.cs](../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AyDemos.cs))

- [x] **C0.9 Rozbudowa `AyDemos`:**
  - Scenariusze wszystkich kształtów obwiedni sprzętowej (0–15) z podglądem okresu obwiedni i rejestru `R13`.
  - Miks tonu i szumu (`R7` maski kanałów A/B/C) oraz weryfikacja w `RunChecks` tłumienia kanału po wyłączeniu tonu i szumu.
  - Stan: wszystkie 16 kształtów obwiedni (AY i YM) były już sprawdzane z `R13`. Doszły: okres obwiedni EP=3 (krok trwa 3× dłużej niż przy EP=1) oraz mikser `R7` dla każdego kanału osobno (tylko ton, tylko szum, cisza, a sąsiedni kanał bez zmian).

## Powiązane materiały

- [Spis treści planu](README.md)
- [Spis układów](../../chips/inventory.md)
