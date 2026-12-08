# Plan maszyny 04: Atari ST — 520ST / 1040ST (`atarist`)

## Cel i zakres

Implementacja maszyny Atari ST z rdzeniem `Cpu68000`, Shifterem, MC68901, YM2149, IKBD/ACIA i DMA/FDC. Pierwszy etap to poziom instrukcji, a nie emulacja dokładna co do cyklu. TOS/GEM wymaga lokalnego ROM-u; testy bez niego sprawdzają urządzenia i interfejs.

**Czego NIE robić w tej wersji (MVP):** brak trików demoscenowych typu overscan / usuwanie ramek (render per linia rastra wystarcza do TOS, GEM i większości gier), brak Blittera z Mega ST/STE, brak DMA stereo z STE, brak ACSI HDD w pierwszej wersji (tylko stacje dyskietek `.st`/`.msa`).

## Stan

- **Status:** `partial`
- **Aktualizacja:** `2026-12-08`
- Gotowe: mapa magistrali i wyjątki BERR, snapshot CPU/RAM/urządzeń, trzy profile, tryby obrazu, podstawowe timery/przerwania MFP, YM/IKBD/MIDI ACIA, sektorowy transfer DMA z `.st`/`.msa`, moduł i testy.
- Ograniczenia: brak ACSI, pełnej matrycy klawiatury, zewnętrznego MIDI i cycle-exact Shiftera/MFP. ROM/TOS boot smoke oraz runtime MCP pozostają do sprawdzenia.

---

## 1. Specyfikacja sprzętowa (sztywna dla wykonawcy)

- **CPU:** `Cpu68000` @ 8,021247 MHz (PAL 50 Hz) / 8,053976 MHz (NTSC 60 Hz).
- **Profile:** `st-520-pal` (512 KiB RAM, TOS 1.00/1.02/1.04), `st-1040-pal` (1 MiB RAM), `st-1040-mono` (monitor SM124 `640×400` 71 Hz).
- **Mapa pamięci (24-bit, zaimplementowane zakresy):**
  - `$000000–$0007FF`: RAM dostępny tylko dla Supervisor; User read/write generuje BERR. Po resecie pierwsze 8 bajtów są cieniem pierwszych wektorów ROM; zapis pod `$000000–$00000007` usuwa cień.
  - RAM profilu mieści się od `$000000`; niezaimplementowane adresy poniżej obszaru I/O zwracają otwartą magistralę. Nie generujemy BERR dla całego nieobsadzonego RAM, bo brak dowodu, że Atari ST robi tak na wszystkich adresach.
  - `$FC0000–$FEFFFF` (192 KiB): TOS 1.00–1.04 lub obraz EmuTOS 192 KiB.
  - `$FF8000–$FFFFFF`: rejestry I/O (tylko tryb Supervisor → w User daje `BERR`):
    - `$FF8001`: konfiguracja pamięci (MMU).
    - `$FF8201–$FF8260`: **Shifter / Video** (baza ekranu jest wyrównywana do 256 bajtów, paleta 16×9-bit RGB `$FF8240–$FF825E`, rozdzielczość `$FF8260`: 0 = `320×200×16`, 1 = `640×200×4`, 2 = `640×400×2`). PAL timing: 512 CPU cycles × 313 linii; mono: 224 × 501.
    - `$FF8604–$FF860D`: kontroler DMA + FDC **WD1772** (adres DMA 24-bit, licznik sektorów, rejestry WD1772).
    - `$FF8800` wybór/rejestr odczytu, `$FF8802` zapis danych **YM2149**; PA0 wybiera stronę, PA1/PA2 aktywnym zerem wybierają napęd A/B. PCM trafia do WinMM i rejestratora WAV zgodnie z ustawieniami audio użytkownika.
    - `$FFFA01–$FFFA2F` (nieparzyste bajty): **MFP MC68901** (GPIP4 ACIA IKBD/MIDI, GPIP5 FDC, GPIP7 aktywne zero dla mono; timery A/B/C/D, priorytet 16 źródeł i EOI). Timery pracują od niezależnego zegara 2.4576 MHz z zachowaną resztą przeliczenia; modele są instrukcyjne, nie cycle-exact.
    - `$FFFC00–$FFFC07`: dwie **ACIA MC6850** — klawiatura/mysz/joysticki **IKBD** (`$FFFC00/$FFFC02`) i MIDI (`$FFFC04/$FFFC06`).
- **Przerwania:**
  - IPL 2: HBL (Horizontal Blank, autowektor).
  - IPL 4: VBL (Vertical Blank 50/60/71 Hz, autowektor).
  - IPL 6: MFP 68901 (wektorowane przez `IM68kBus.AcknowledgeInterrupt(6)` — timery A–D, ACIA IKBD, FDC).
- **Nośniki:** `.st` i `.msa` obsługiwane jako obrazy sektorowe w pamięci. MSA musi zaczynać się od ścieżki 0, geometria i RLE są walidowane. Eject zapisuje zmiany przez `MediaFileVersion`; plik obrazu jest wyłączny dla zapisującego uchwytu `MediaLocks`.

---

## 2. Pliki do utworzenia

```text
src/Emulation/WpfApp4.Emu.Machines.AtariSt/
  WpfApp4.Emu.Machines.AtariSt.csproj    // Referencja do Cpu.M68000 i Devices.Ay
  AtariStProfile.cs
  AtariStBus.cs                          // IM68kBus; nie używa IDirectBigEndianRamBus, chroni FC/overlay/I/O
  AtariStShifter.cs                      // 3 tryby planarne (320x200x16, 640x200x4, 640x400x2) + HBL/VBL
  Mfp68901.cs                            // GPIP, 4 timery (A/B/C/D), kontroler przerwań wektorowanych IPL 6
  AtariStIkbd.cs                         // ACIA 6850 + HLE mikrokontrolera IKBD (klawiatura, mysz, 2 joysticki)
  AtariStDmaFdc.cs                       // DMA + WD1772 + obsługa .st i .msa
  AtariStMachine.cs                      // Machine + YM2149 (Devices.Ay) + frame/joystick contracts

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

- [x] **Krok 1 — `AtariStBus` z obsługą `BERR`:**
  - Mapa z sekcji 1, cień wektorów i User BERR dla `$000000–$0007FF` oraz `$FF8000–$FFFFFF`; nieobsadzone RAM nie jest bezpodstawnie oznaczane jako BERR.
  - Test: w trybie User odczyt `$FF8240` zgłasza Bus Error (wektor 2); w Supervisor odczytuje rejestr palety.

- [x] **Krok 2 — `Mfp68901` (timery i przerwania wektorowane IPL 6):**
  - Zaimplementuj rejestry `GPIP`, `IERA/B`, `IPRA/B`, `ISRA/B`, `IMRA/B`, `VR` (wektor bazowy `$40`), 4 timery (szczególnie Timer C 200 Hz dla TOS i Timer B liczący linie rastra).
  - Test: wygaśnięcie Timera C ustawia bit w `IPRB` i zwraca poprawny numer wektora w `AcknowledgeInterrupt(6)`.

- [x] **Krok 3 — `AtariStShifter` (3 tryby graficzne):**
  - Zaimplementuj dekodowanie bitplanów (słowa 16-bitowe przeplatane co 4/2/1 planów) i konwersję 9-bitowej palety ST (`0x0RGB`, 3 bity na kanał) do ARGB32 bez alokacji.
  - Generuj HBL (IPL 2) i VBL (IPL 4) na liniach rastra.
  - Test: znane słowa bitplanów i paleta dają oczekiwane kolory w trybach Low, Medium i High.

- [x] **Krok 4 — YM2149 oraz IKBD/ACIA (podstawowy HLE):**
  - Podepnij istniejący `WpfApp4.Emu.Devices.Ay` pod `$FF8800/$FF8802` (zegar 2 MHz) i podłącz Port A YM2149 do wyboru stacji/strony FDC; udostępnij PCM hostowemu odtwarzaczowi i WAV.
  - Zaimplementuj ACIA 6850 (`$FFFC00/$FFFC02`) + HLE pakietów IKBD (reset `0x80 0x01`, pakiety myszy `0xF8–0xFB`, klawisze make/break, joysticki `0xFE`/`0xFF`).
  - IKBD odpowiada `0xF0` dopiero po pełnej sekwencji `0x80 0x01`; MIDI ACIA jest osobna, ale nie ma backendu hostowego. PCM YM jest odtwarzane i nagrywane do WAV przez standardowe kontrakty aplikacji.

- [x] **Krok 5 — `AtariStDmaFdc` (WD1772 + `.st`/`.msa`):**
  - Zaimplementuj transfer DMA pomiędzy FDC a ST-RAM, komendy `RESTORE`, `SEEK`, `READ SECTOR`, `WRITE SECTOR` oraz loader `.st` i `.msa` z `IMediaHolder`/`MediaLocks`/`MediaFileVersion`.
  - Test: odczyt sektora 1 ścieżki 0 przez DMA zapisuje 512 bajtów pod adres bazowy DMA i zgłasza FDC IRQ na MFP GPIP bit 5.

- [x] **Krok 6 — moduł WPF, audio i media:**
  - Moduł scoped, profile, podstawowe wejście, media UI, audio/WAV, PL/EN i standardowe runtime insert/eject są dodane.
  - ROM smoke: uruchomić, gdy lokalny obraz 192 KiB istnieje; bez ROM-u test boot nie jest wykonywany.
  - Pozostało: MCP smoke, walidatory docs/checklist i pełny build/test solution.

## Pliki ROM i binarne do testów (ignorowane w git)

- **Katalog lokalny:** `roms/atarist/` (automatycznie ignorowany przez regułę `**/roms/*` w `.gitignore`).
- **Co tu umieścić (tylko do lokalnej weryfikacji sprzętu):**
  - **EmuTOS** (`etos192k.img` lub `etos192.img`, dokładnie 192 KiB — open-source GPL zamiennik TOS): `https://emutos.sourceforge.io/` (`https://github.com/emutos/emutos/releases`).
  - Oryginalny zrzut z własnego sprzętu: `tos104.img` (192 KiB; pozostałe nazwy nie są wczytywane przez moduł).
  - Testowe dyskietki `.st`/`.msa`: otwarte narzędzia diagnostyczne i darmowe oprogramowanie z archiwów Atari ST (np. testy MFP/Shifter/YM2149 z projektu Hatari `https://github.com/hatari/hatari`).
- **Zasada:** pliki pozostają wyłącznie lokalnie w `roms/atarist/` (git-ignored); testy bez ROM-u pomijają się czysto.

## Ograniczenia

- Brak overscanu (trików z przełączaniem częstotliwości 50/60 Hz w połowie linii) i brak Blittera STE w MVP.
- ROM-y TOS wymagane lokalnie w `roms/atarist/` (nigdy w git).

## MCP

Obsługa przez `machines_control`, `emulator_control` (`power_on`, `run`, `reset`, `set_joystick`, `debug_*`, `save_state`) i standardową ścieżkę insert/eject dla dyskietek `.st`/`.msa`. Debugger adresuje tylko dolne 64 KiB.

## Powiązane materiały

- [Indeks planów 68000](README.md)
- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
