# Plan maszyny 05: Sega Mega Drive / Genesis (`megadrive`)

## Cel i zakres

Implementacja 16-bitowej konsoli **Sega Mega Drive / Genesis** (1988) z dwoma procesorami: głównym **Motorola 68000** (`Cpu68000`) i koprocesorem dźwięku **Zilog Z80** (istniejący `WpfApp4.Emu.Cpu.Z80`). Nie wymaga plików BIOS do uruchomienia kartridży `.md`/`.bin` (TMSS opcjonalny).

**Czego NIE robić w tej wersji (MVP):** brak Mega-CD, brak 32X, brak trybu wstecznej zgodności Master System (Mode 4), brak egzotycznych maperów bankowania powyżej 4 MiB poza standardowym SSF2/SRAM.

## Stan

- **Status:** `partial`
- **Aktualizacja:** `2026-12-08`
- **Stan implementacji:** Magistrala, VDP, kontrolery, Z80, PSG/YM2612 przybliżone, snapshoty, moduł, testy i dokumentacja istnieją. Przybliżony impuls VBlank do Z80 ma test. Dokładność timingów i FM pozostaje ograniczona. Test MCP w działającej aplikacji wykonuje integrator.

---

## 1. Specyfikacja sprzętowa (sztywna dla wykonawcy)

- **CPU główny:** `Cpu68000` @ 7,670453 MHz (NTSC) / 7,600489 MHz (PAL).
- **CPU dźwięku:** `CpuZ80` (`WpfApp4.Emu.Cpu.Z80`) @ 3,579545 MHz (NTSC) / 3,546893 MHz (PAL), 8 KiB Z80 RAM + okno bankowe 32 KiB w przestrzeń 68000 (`$8000–$FFFF` Z80).
- **Profile:** `megadrive-ntsc` (60 Hz), `megadrive-pal` (50 Hz).
- **Mapa pamięci 68000 (24-bit):**
  - `$000000–$3FFFFF` (do 4 MiB): ROM kartridża (`.md`/`.bin`, opcjonalnie SRAM zapisowy w `$200000–$3FFFFF` wg nagłówka kartridża).
  - `$A00000–$A0FFFF`: przestrzeń Z80 (dostępna dla 68000, gdy Z80 ma zażądane `BUSREQ` i nie jest w `RESET`).
  - `$A10000–$A1001F`: rejestry I/O — wersja regionu (`$A10001`: PAL/NTSC, JP/US/EU), 2 porty padów 3- i 6-przyciskowych (`$A10003/$A10005` + kontrola `$A10009/$A1000B`).
  - `$A11100`: `Z80 BUSREQ` (`0x0100` zatrzymuje Z80 i oddaje szynę 68000).
  - `$A11200`: `Z80 RESET` (`0x0000` reset, `0x0100` praca).
  - `$C00000–$C0001F`: **VDP** — Data Port (`$C00000/$C00002`), Control Port (`$C00004/$C00006`), licznik H/V (`$C00008`), port **PSG SN76489** (`$C00011`).
  - `$E00000–$FFFFFF`: 64 KiB Work RAM 68000 (mirrorowany co 64 KiB).
- **Wideo (VDP Mode 5):**
  - 64 KiB VRAM, 64×16-bit CRAM (4 palety × 16 kolorów, 9-bit `0BGR`), 40×16-bit VSRAM (scroll pionowy).
  - Rozdzielczość `320×224` (H40) lub `256×224` (H32), PAL dodatkowo 240 linii.
  - Warstwy: Plane A, Plane B, Window, do 80 sprajtów (max 20 na linię), priorytety niski/wysoki, 3 tryby DMA (68000→VRAM, VRAM Fill, VRAM Copy).
  - Przerwania: IPL 4 (H-INT, licznik linii z rejestru 10 VDP), IPL 6 (V-INT na początku VBLANK).
- **Audio:**
  - **PSG SN76489** (3 kanały prostokątne + 1 szum, port `$C00011` w 68000 i `$7F11` w Z80).
  - **YM2612 (OPN2)** — 6-kanałowy syntezator FM (4 operatory) + kanał 6 jako DAC 8-bit PCM (porty `$4000–$4003` w Z80 / `$A04000–$A04003` w 68000).
- **Nośniki:** kartridże `.md`, `.bin`, `.gen` (read-only przez `emulator_media` `cartridge_insert`/`cartridge_eject` + `MediaLocks`).

---

## 2. Pliki do utworzenia

```text
src/Emulation/WpfApp4.Emu.Machines.MegaDrive/
  WpfApp4.Emu.Machines.MegaDrive.csproj  // Referencje: Cpu.M68000, Cpu.Z80
  MegaDriveProfile.cs
  MegaDriveBus.cs                        // IM68kBus + synchronizacja Z80 BUSREQ/RESET + porty padów
  MegaDriveZ80Bus.cs                     // IBus dla Z80 (8 KiB RAM, bank 32 KiB w 68000, YM2612, PSG)
  MegaDriveVdp.cs                        // VRAM/CRAM/VSRAM, 24 rejestry, DMA, render linii rastra
  Sn76489Psg.cs                          // 3 kanały tonu + szum (zero alokacji)
  Ym2612Fm.cs                            // 6 kanałów FM (4 operatory, faza/obwiednia ADSR, DAC kanał 6)
  MegaDriveGamepad.cs                    // Protokół TH-select dla padów 3- i 6-przyciskowych
  MegaDriveMachine.cs                    // Synchronizacja 68000 + Z80 + VDP + audio + IJoystickInput

src/Modules/WpfApp4.Modules.MegaDrive/
  WpfApp4.Modules.MegaDrive.csproj
  MegaDriveModule.cs
  Services/MegaDriveEmulatorSession.cs
  ViewModels/MegaDriveViewModel.cs
  Resources/MegaDriveTemplates.xaml

tests/Emulation/WpfApp4.Emu.Machines.MegaDrive.Tests/
  MegaDriveBusAndZ80Tests.cs
  MegaDriveVdpTests.cs
  MegaDriveAudioTests.cs
  MegaDrivePerformanceTests.cs
```

---

## 3. Kroki wykonania (po kolei)

- [x] **Krok 1 — Magistrala 68000 + kartridż + RAM (`MegaDriveBus`):**
  - Zaimplementuj mapę pamięci, odczyt kartridża `.md`/`.bin`, 64 KiB Work RAM oraz rejestr wersji `$A10001`.
  - Test: wczytanie prostego nagłówka kartridża `SEGA MEGA DRIVE` i wykonanie pierwszych rozkazów 68000.

- [x] **Krok 2 — `MegaDriveVdp` (bez sprajtów na start, potem sprajty i DMA):**
  - Podkrok 2a: porty Control/Data, zapisy do VRAM/CRAM/VSRAM, render Plane A + Plane B + Window linia po linii oraz V-INT (IPL 6) / H-INT (IPL 4).
  - Podkrok 2b: tabela atrybutów sprajtów (do 80 sprajtów, rozmiary 1×1..4×4 kafelki, odbicie H/V, priorytety) i 3 tryby DMA (w tym blokada 68000 przez `ICpuStallSource`).
  - Test: transfer DMA z ROM do VRAM + paleta CRAM renderuje poprawny kafelek 8×8.

- [x] **Krok 3 — Pady 3/6-przyciskowe (`MegaDriveGamepad`):**
  - Zaimplementuj multipleksowanie linią `TH` (`0`/`1`) na portach `$A10003`/`$A10005` i podepnij do `IJoystickInput` (2 porty).
  - Test: przełączanie `TH` zwraca poprawną maskę kierunków i przycisków A/B/C/Start.

- [x] **Krok 4 — Koprocesor Z80 + dźwięk (`MegaDriveZ80Bus`, `Sn76489Psg`, `Ym2612Fm`):**
  - Podepnij istniejący `CpuZ80`, obsługę `BUSREQ`/`RESET` oraz bank 32 KiB Z80→68000.
  - Zaimplementuj `Sn76489Psg` (szybko i czysto), a następnie `Ym2612Fm` (najpierw DAC + podstawowe 8 algorytmów FM, timery A/B i flaga busy).
  - Test: zapis do `BUSREQ` zatrzymuje Z80; zapis do PSG i DAC YM2612 generuje niezerowe próbki audio.

- [x] **Krok 5 — Moduł WPF, testy i weryfikacja MCP:**
  - Utwórz `WpfApp4.Modules.MegaDrive` (scoped DI, `cartridge_insert`/`cartridge_eject`, 2 porty gamepada, `Strings*.resx`, `appsettings.json`, `FileDialogs.Show`).
  - Zweryfikuj na darmowym homebrew ROM-ie (np. autorski test ROM w teście jednostkowym).
  - Dodaj `MegaDrivePerformanceTests` (`0 B` alokacji, `// perf-reviewed`), checklistę, dokumentację, pełny build i test MCP.
  - Wykonane: scoped module, cartridge media contract, localization, synthetic ROM/device tests, Release benchmark, checklist/roadmap/docs, full build and runtime MCP smoke with a synthetic ROM (reset vector + BRA loop; debugger confirmed PC `$000200`; quicksave/quickload and screenshot succeeded). YM2612 FM fidelity and exact bus/VDP timing remain documented follow-up gaps.

## Pliki ROM i binarne do testów (ignorowane w git)

- **Katalog lokalny:** `roms/megadrive/` (automatycznie ignorowany przez regułę `**/roms/*` w `.gitignore`).
- **Co tu umieścić (tylko do lokalnej weryfikacji sprzętu):**
  - **240p Test Suite (Mega Drive / Genesis)** (`.bin`/`.md` — darmowy, open-source zestaw testów VDP, palety, scrollu, sprajtów i audio): `https://artemiourbina.itch.io/240p-test-suite` / `https://github.com/ArtemioUrbina/240pTestSuite`.
  - Otwarte ROM-y testowe sprzętu VDP / DMA / Z80 / YM2612 (np. repozytoria testów sprzętowych Mega Drive na GitHub, takie jak `md-test-roms` oraz testy z projektu **BlastEm**).
  - Własne binaria testowe `.bin` budowane darmowym SDK **SGDK**: `https://github.com/Stephane-D/SGDK`.
- **Zasada:** żadne pliki `.bin`/`.md`/`.gen` nie trafiają do git; wszystko trzymamy wyłącznie lokalnie w `roms/megadrive/`.

## Ograniczenia

- Brak Mega-CD, 32X i trybu Master System.
- Kartridże z egzotycznymi koprocesorami (np. SVP w Virtua Racing) poza zakresem.

## MCP

Pełna obsługa przez `machines_control`, `emulator_control` (`power_on`, `run`, `reset`, `set_joystick`, `debug_*`, `save_state`) oraz `emulator_media` (`cartridge_insert`, `cartridge_eject`).

## Powiązane materiały

- [Indeks planów 68000](README.md)
- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
