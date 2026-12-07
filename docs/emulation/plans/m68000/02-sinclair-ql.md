# Plan maszyny 02: Sinclair QL (`sinclairql`)

## Cel i zakres

Implementacja komputera **Sinclair QL** (1984) opartego na procesorze MC68008 (programowo zgodnym z `Cpu68000`, z 8-bitową szyną danych i 20-bitową przestrzenią adresową 1 MiB) z systemem QDOS (ROM lokalny w `roms/sinclairql/`, nigdy w repozytorium).

**Czego NIE robić w tej wersji (MVP):** brak sieci QL Network (QNET), brak emulacji fizycznego mikrokontrolera 8049 na poziomie instrukcji (zastąpiony deterministycznym HLE protokołu IPC), brak kart rozszerzeń Gold Card.

## Stan

- **Status:** `plan`
- **Aktualizacja:** `2026-12-07`

---

## 1. Specyfikacja sprzętowa (sztywna dla wykonawcy)

- **CPU:** `Cpu68000` @ 7,5 MHz (maska adresowa 20-bit `0x0FFFFF` w magistrali QL).
- **Profile:** `ql-js` (ROM JS 48 KiB, 128 KiB RAM), `ql-mg` (ROM MG, 128 KiB RAM), `ql-js-640k` (ROM JS + rozszerzenie 512 KiB RAM).
- **Mapa pamięci (20-bit):**
  - `$00000–$0BFFF` (48 KiB): QDOS ROM (tylko odczyt; opcjonalny slot ROM `$0C000–$0FFFF`).
  - `$18000–$180FF`: rejestry I/O układów **ZX8301 (Master Chip)** i **ZX8302 (Peripheral Chip)**:
    - `$18000–$18003`: RTC (32-bitowy licznik sekund od 1961-01-01).
    - `$18002` (zapis): kontrola transmisji / Microdrive.
    - `$18003`: komunikacja z IPC 8049 (zapis komend / odczyt statusu).
    - `$18020`: rejestr statusu/wyboru Microdrive i RS-232.
    - `$18021`: rejestr przerwań (bit 3 = VSYNC 50 Hz, bit 4 = ext, zapis kasuje/maskuje).
    - `$18022` / `$18023`: zapis/odczyt danych Microdrive.
    - `$18063` (zapis): rejestr trybu wideo ZX8301 (bit 3 = tryb 4/8 kolorów, bit 7 = ekran 0 `$20000` lub ekran 1 `$28000`, bit 1 = wygaszenie).
  - `$20000–$27FFF` (32 KiB): Ekran 0 (VRAM).
  - `$28000–$2FFFF` (32 KiB): Ekran 1 / RAM użytkownika.
  - `$30000–$3FFFF`: pozostały RAM bazowy (razem 128 KiB), opcjonalnie do `$BFFFF` dla `ql-js-640k`.
- **Wideo (ZX8301):**
  - Tryb 4-kolorowy: `512×256` (czarny, czerwony, zielony, biały — 2 bity/piksel rozbite na parę bajtów słowa).
  - Tryb 8-kolorowy: `256×256` (3 bity koloru + 1 bit flash).
  - Przerwanie VSYNC 50 Hz (IPL poziom 2).
- **IPC (Intel 8049 HLE):**
  - Obsługa komend protokołu szeregowego IPC: odczyt kolejki klawiatury, odczyt wiersza matrycy klawiszy, dźwięk (prosty generator tonów przez `IAudioStreamSource`), status portów szeregowych.
- **Nośniki:** obrazy **Microdrive `.mdv`** (2 napędy `mdv1_`, `mdv2_`, 255 sektorów × 512 B + nagłówki; implementacja `IMediaHolder` + `MediaLocks` + `MediaFileVersion`).

---

## 2. Pliki do utworzenia

```text
src/Emulation/WpfApp4.Emu.Machines.SinclairQl/
  WpfApp4.Emu.Machines.SinclairQl.csproj
  SinclairQlProfile.cs
  SinclairQlBus.cs              // IM68kBus (20-bit), mapowanie ROM/RAM/IO
  Zx8301Video.cs                // Render 512x256 (4 kol.) i 256x256 (8 kol.) + VSYNC 50 Hz
  Zx8302Peripheral.cs           // RTC, maska przerwań, interfejs Microdrive
  QlIpcHle.cs                   // Protokół komend IPC 8049 (klawiatura + beeper)
  QlMicrodriveImage.cs          // Odczyt/zapis obrazów .mdv
  SinclairQlMachine.cs          // Złożenie Machine + IMachineFrameDisplay + IAudioStreamSource

src/Modules/WpfApp4.Modules.SinclairQl/
  WpfApp4.Modules.SinclairQl.csproj
  SinclairQlModule.cs
  Services/SinclairQlEmulatorSession.cs
  ViewModels/SinclairQlViewModel.cs
  Resources/SinclairQlTemplates.xaml

tests/Emulation/WpfApp4.Emu.Machines.SinclairQl.Tests/
  SinclairQlBusAndVideoTests.cs
  QlIpcHleTests.cs
  QlMicrodriveTests.cs
  SinclairQlPerformanceTests.cs
```

---

## 3. Kroki wykonania (po kolei)

- [ ] **Krok 1 — Magistrala i pamięć (`SinclairQlBus`):**
  - Zaimplementuj 20-bitową mapę pamięci, ROM read-only `$00000–$0BFFF`, RAM `$20000–$3FFFF` (lub `$BFFFF`).
  - Test: poprawność mapowania, brak możliwości nadpisania ROM-u.

- [ ] **Krok 2 — Wideo `Zx8301Video` i przerwanie 50 Hz:**
  - Zaimplementuj dekodowanie bajtów parzysty/nieparzysty dla trybów `512×256×4` i `256×256×8` bezpośrednio do bufora ARGB32 (zero alokacji na klatkę).
  - Co 150 000 cykli (7,5 MHz / 50 Hz) ustawiaj flagę VSYNC w `Zx8302Peripheral` i zgłaszaj IPL poziom 2.
  - Test: znany wzorzec bajtów w `$20000` daje oczekiwane kolory pikseli w obu trybach.

- [ ] **Krok 3 — `QlIpcHle` (klawiatura + prosty dźwięk):**
  - Zaimplementuj maszynę stanów nibble-by-nibble dla portu `$18003`: komendy `0x01` (status), `0x08` (odczyt kolejki klawiszy), `0x09` (odczyt wiersza klawiatury), `0x0A` (beep).
  - Test: sekwencja komendy `0x08` zwraca wciśnięty klawisz zgodnie z protokołem QDOS.

- [ ] **Krok 4 — Microdrive `.mdv` (`QlMicrodriveImage` + `Zx8302Peripheral`):**
  - Obsłuż format `.mdv` (sektory z preambułą, nagłówkiem i sumą kontrolną), z blokadą zapisu przez `MediaLocks` i `MediaFileVersion`.
  - Test: wczytanie obrazu `.mdv` i odczyt katalogu/sektora przez rejestry `$18020–$18023`.

- [ ] **Krok 5 — Moduł WPF, testy z ROM-em i weryfikacja:**
  - Utwórz `WpfApp4.Modules.SinclairQl` (scoped DI, `RasterMachineView`, `Strings*.resx`, `appsettings.json`, `FileDialogs.Show`).
  - Dodaj test integracyjny z opcjonalnym lokalnym ROM-em `roms/sinclairql/ql_js.rom` (pomijany, gdy brak ROM-u): start do ekranu wyboru monitora F1/F2 i promptu SuperBASIC.
  - Dodaj `SinclairQlPerformanceTests` (`0 B` alokacji, `// perf-reviewed`), wpis do `emulation-checklist.ps1`, `machines-roadmap.md`, `architecture.md`, pełny build + MCP smoke test.

## Pliki ROM i binarne do testów (ignorowane w git)

- **Katalog lokalny:** `roms/sinclairql/` (automatycznie ignorowany przez regułę `**/roms/*` w `.gitignore`).
- **Co tu umieścić (tylko do lokalnej weryfikacji sprzętu):**
  - **Minerva ROM** (`minerva.rom`, 48 KiB — otwarty, legalny zamiennik QDOS idealny do weryfikacji sprzętu bez oryginalnego ROM-u): projekt open-source `https://github.com/SinclairQL/Minerva` oraz archiwum QL `https://www.dilwyn.uk/qlrom/index.html`.
  - Oryginalny zrzut z własnego sprzętu: `ql_js.rom` lub `ql_mg.rom` (48 KiB).
  - Testowe obrazy Microdrive `.mdv` (np. public-domain narzędzia diagnostyczne QL ze strony `https://www.dilwyn.uk/`).
- **Zasada:** pliki pozostają wyłącznie lokalnie w `roms/sinclairql/` i nigdy nie trafiają do git; testy bez ROM-u pomijają się czysto.

## Ograniczenia

- Brak sieci QNET i brak fizycznej emulacji 8049 (HLE wystarcza do QDOS i większości oprogramowania).
- ROM-y QDOS wymagane lokalnie w `roms/sinclairql/` (nigdy w git).

## MCP

Sterowanie przez `machines_control`, `emulator_control` (`power_on`, `run`, `reset`, `send_text`, `debug_*`, `save_state`) oraz `emulator_media` (Microdrive `.mdv`).

## Powiązane materiały

- [Indeks planów 68000](README.md)
- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
