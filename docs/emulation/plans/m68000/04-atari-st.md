# Plan maszyny 04: Atari ST — 520ST / 1040ST (`atarist`)

## Cel i zakres

Implementacja komputera **Atari ST** (520ST / 1040ST, 68000 @ 8 MHz) z systemem TOS/GEM. Maszyna wykorzystuje już istniejący w `WpfApp4` układ dźwiękowy z rodziny AY/YM (`WpfApp4.Emu.Devices.Ay`) oraz dobrze znany wzorzec FDC z rodziny WD17xx.

**Czego NIE robić w tej wersji (MVP):** brak trików demoscenowych typu overscan / usuwanie ramek (render per linia rastra wystarcza do TOS, GEM i większości gier), brak Blittera z Mega ST/STE, brak DMA stereo z STE, brak ACSI HDD w pierwszej wersji (tylko stacje dyskietek `.st`/`.msa`).

## Stan

- **Status:** `plan`
- **Aktualizacja:** `2026-12-07`

---

## 1. Specyfikacja sprzętowa (sztywna dla wykonawcy)

- **CPU:** `Cpu68000` @ 8,021247 MHz (PAL 50 Hz) / 8,053976 MHz (NTSC 60 Hz).
- **Profile:** `st-520-pal` (512 KiB RAM, TOS 1.00/1.02/1.04), `st-1040-pal` (1 MiB RAM), `st-1040-mono` (monitor SM124 `640×400` 71 Hz).
- **Mapa pamięci (24-bit):**
  - `$000000–$000007`: przy resecie mapowane z początku TOS ROM (wektory SSP/PC; zapis pod `$000000–$0007FF` wymaga trybu Supervisor → inaczej Bus Error `BERR`!).
  - `$000008–$3FFFFF`: ST-RAM (512 KiB / 1 MiB / do 4 MiB; dostęp powyżej fizycznego RAM-u lub do nieużywanych obszarów I/O generuje `BERR`, co TOS wykorzystuje do detekcji rozmiaru pamięci!).
  - `$FC0000–$FEFFFF` (192 KiB): TOS 1.00–1.04 ROM (oraz `$E00000–$E3FFFF` dla TOS 1.06/2.06).
  - `$FA0000–$FBFFFF` (128 KiB): slot kartridża ROM.
  - `$FF8000–$FFFFFF`: rejestry I/O (tylko tryb Supervisor → w User daje `BERR`):
    - `$FF8001`: konfiguracja pamięci (MMU).
    - `$FF8201–$FF8260`: **Shifter / Video** (adres bazy ekranu `$FF8201/$FF8203`, paleta 16×9-bit RGB `$FF8240–$FF825E`, rozdzielczość `$FF8260`: 0 = `320×200×16`, 1 = `640×200×4`, 2 = `640×400×2`).
    - `$FF8604–$FF860D`: kontroler DMA + FDC **WD1772** (adres DMA 24-bit, licznik sektorów, rejestry WD1772).
    - `$FF8800–$FF8803`: **YM2149** (dźwięk 3-kanałowy + Port A: wybór stacji A/B i strony dyskietki!).
    - `$FFFA01–$FFFA2F` (nieparzyste bajty): **MFP MC68901** (GPIP — m.in. wykrywanie monitora mono/kolor na bicie 7 i FDC IRQ na bicie 5; timery A/B/C/D; przerwania wektorowane IPL poziom 6, wektory `$40–$4F`).
    - `$FFFC00–$FFFC07`: dwie **ACIA MC6850** — klawiatura/mysz/joysticki **IKBD** (`$FFFC00/$FFFC02`) i MIDI (`$FFFC04/$FFFC06`).
- **Przerwania:**
  - IPL 2: HBL (Horizontal Blank, autowektor).
  - IPL 4: VBL (Vertical Blank 50/60/71 Hz, autowektor).
  - IPL 6: MFP 68901 (wektorowane przez `IM68kBus.AcknowledgeInterrupt(6)` — timery A–D, ACIA IKBD, FDC).
- **Nośniki:** dyskietki `.st` (surowy obraz sektorowy) oraz `.msa` (skompresowany Magic Shadow Archiver — dekompresja RLE przy wczytaniu).

---

## 2. Pliki do utworzenia

```text
src/Emulation/WpfApp4.Emu.Machines.AtariSt/
  WpfApp4.Emu.Machines.AtariSt.csproj    // Referencja do Cpu.M68000 i Devices.Ay
  AtariStProfile.cs
  AtariStBus.cs                          // IM68kBus + IDirectBigEndianRamBus + BERR dla User I/O i poza RAM
  AtariStShifter.cs                      // 3 tryby planarne (320x200x16, 640x200x4, 640x400x2) + HBL/VBL
  Mfp68901.cs                            // GPIP, 4 timery (A/B/C/D), kontroler przerwań wektorowanych IPL 6
  AtariStIkbd.cs                         // ACIA 6850 + HLE mikrokontrolera IKBD (klawiatura, mysz, 2 joysticki)
  AtariStDmaFdc.cs                       // DMA + WD1772 + obsługa .st i .msa
  AtariStMachine.cs                      // Machine + YM2149 (Devices.Ay) + IMachineFrameDisplay + IJoystickInput

src/Modules/WpfApp4.Modules.AtariSt/
  WpfApp4.Modules.AtariSt.csproj
  AtariStModule.cs
  Services/AtariStEmulatorSession.cs
  ViewModels/AtariStViewModel.cs
  Resources/AtariStTemplates.xaml

tests/Emulation/WpfApp4.Emu.Machines.AtariSt.Tests/
  AtariStBusBerrTests.cs
  AtariStShifterTests.cs
  Mfp68901Tests.cs
  AtariStIkbdAndFdcTests.cs
  AtariStPerformanceTests.cs
```

---

## 3. Kroki wykonania (po kolei)

- [ ] **Krok 1 — `AtariStBus` z obsługą `BERR`:**
  - Zaimplementuj mapę pamięci z sekcji 1, mirrorowanie wektorów `$000000–$000007` z TOS ROM oraz sygnalizowanie `BERR` przy dostępie poza fizyczny RAM i przy dostępie User do `$000000–$0007FF` oraz `$FF8000–$FFFFFF`.
  - Test: w trybie User odczyt `$FF8240` zgłasza Bus Error (wektor 2); w Supervisor odczytuje rejestr palety.

- [ ] **Krok 2 — `Mfp68901` (timery i przerwania wektorowane IPL 6):**
  - Zaimplementuj rejestry `GPIP`, `IERA/B`, `IPRA/B`, `ISRA/B`, `IMRA/B`, `VR` (wektor bazowy `$40`), 4 timery (szczególnie Timer C 200 Hz dla TOS i Timer B liczący linie rastra).
  - Test: wygaśnięcie Timera C ustawia bit w `IPRB` i zwraca poprawny numer wektora w `AcknowledgeInterrupt(6)`.

- [ ] **Krok 3 — `AtariStShifter` (3 tryby graficzne):**
  - Zaimplementuj dekodowanie bitplanów (słowa 16-bitowe przeplatane co 4/2/1 planów) i konwersję 9-bitowej palety ST (`0x0RGB`, 3 bity na kanał) do ARGB32 bez alokacji.
  - Generuj HBL (IPL 2) i VBL (IPL 4) na liniach rastra.
  - Test: znane słowa bitplanów i paleta dają oczekiwane kolory w trybach Low, Medium i High.

- [ ] **Krok 4 — Dźwięk YM2149 i `AtariStIkbd`:**
  - Podepnij istniejący `WpfApp4.Emu.Devices.Ay` pod `$FF8800/$FF8802` (zegar 2 MHz) i podłącz Port A YM2149 do wyboru stacji/strony FDC.
  - Zaimplementuj ACIA 6850 (`$FFFC00/$FFFC02`) + HLE pakietów IKBD (reset `0x80 0x01`, pakiety myszy `0xF8–0xFB`, klawisze make/break, joysticki `0xFE`/`0xFF`).
  - Test: wysłanie komendy resetu IKBD zwraca `0xF1` przez ACIA i zgłasza przerwanie MFP.

- [ ] **Krok 5 — `AtariStDmaFdc` (WD1772 + `.st`/`.msa`):**
  - Zaimplementuj transfer DMA pomiędzy FDC a ST-RAM, komendy `RESTORE`, `SEEK`, `READ SECTOR`, `WRITE SECTOR` oraz loader `.st` i `.msa` z `IMediaHolder`/`MediaLocks`/`MediaFileVersion`.
  - Test: odczyt sektora 1 ścieżki 0 przez DMA zapisuje 512 bajtów pod adres bazowy DMA i zgłasza FDC IRQ na MFP GPIP bit 5.

- [ ] **Krok 6 — Moduł WPF, test z TOS-em i weryfikacja:**
  - Utwórz `WpfApp4.Modules.AtariSt` (scoped DI, mysz + 2 joysticki `IJoystickInput`, `Strings*.resx`, `appsettings.json`).
  - Test z opcjonalnym lokalnym ROM-em `roms/atarist/tos104.img`: TOS przechodzi test pamięci (detekcja przez `BERR`) i wyświetla pulpit GEM.
  - Dodaj `AtariStPerformanceTests` (`0 B` alokacji, `// perf-reviewed`), checklistę, dokumentację, pełny build i weryfikację MCP.

## Pliki ROM i binarne do testów (ignorowane w git)

- **Katalog lokalny:** `roms/atarist/` (automatycznie ignorowany przez regułę `**/roms/*` w `.gitignore`).
- **Co tu umieścić (tylko do lokalnej weryfikacji sprzętu):**
  - **EmuTOS** (`etos192k.img` lub `etos256k.img` — w 100% legalny, open-source GPL zamiennik TOS, najlepszy do testowania `BERR`, MFP, Shiftera, IKBD i FDC bez oryginalnego ROM-u Atari): `https://emutos.sourceforge.io/` (`https://github.com/emutos/emutos/releases`).
  - Oryginalny zrzut z własnego sprzętu: `tos100.img` / `tos102.img` / `tos104.img` (192 KiB).
  - Testowe dyskietki `.st`/`.msa`: otwarte narzędzia diagnostyczne i darmowe oprogramowanie z archiwów Atari ST (np. testy MFP/Shifter/YM2149 z projektu Hatari `https://github.com/hatari/hatari`).
- **Zasada:** pliki pozostają wyłącznie lokalnie w `roms/atarist/` (git-ignored); testy bez ROM-u pomijają się czysto.

## Ograniczenia

- Brak overscanu (trików z przełączaniem częstotliwości 50/60 Hz w połowie linii) i brak Blittera STE w MVP.
- ROM-y TOS wymagane lokalnie w `roms/atarist/` (nigdy w git).

## MCP

Pełna obsługa przez `machines_control`, `emulator_control` (`power_on`, `run`, `reset`, `set_joystick`, `debug_*`, `save_state`) i `emulator_media` (dyskietki `.st`/`.msa`).

## Powiązane materiały

- [Indeks planów 68000](README.md)
- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
