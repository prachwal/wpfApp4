# Plan maszyny 06: Apple Lisa (`applelisa`)

## Cel i zakres

Implementacja komputera **Apple Lisa** (Lisa 2 / Macintosh XL, 68000 @ 5 MHz). Kluczową cechą wyróżniającą Lisę jest sprzętowe **MMU segmentowe** (128 segmentów × 128 KiB, 4 konteksty pamięci), ściśle sprzężone z obsługą wyjątków `Bus Error` (`BERR`) w `Cpu68000`.

**Czego NIE robić w tej wersji (MVP):** brak wczesnych stacji 5,25" Twiggy (skupienie na Lisa 2 ze stacją Sony 3,5" 400K), brak kart rozszerzeń w slotach równoległych poza standardowym dyskiem twardym ProFile, brak pełnej emulacji instrukcji mikrokontrolera COPS (wystarczy deterministyczny HLE klawiatury/myszy/RTC).

## Stan

- **Status:** `plan`
- **Aktualizacja:** `2026-12-07`

---

## 1. Specyfikacja sprzętowa (sztywna dla wykonawcy)

- **CPU:** `Cpu68000` @ 5,000 MHz.
- **Profile:** `lisa2-5` (512 KiB / 1 MiB RAM, stacja Sony 400K + dysk ProFile 5 MiB), `lisa2-10` (1 MiB RAM, wewnętrzny dysk Widget 10 MiB).
- **MMU segmentowe (rdzeń architektury Lisy):**
  - 4 konteksty (`SEG1`, `SEG2` + tryb `Setup` przy starcie): 128 rejestrów segmentowych na kontekst (po dwa rejestry 16-bit: `SOR` — baza fizyczna, `SLR` — limit i typ dostępu: RO/RW/Stack/IO/Invalid).
  - W trybie `Setup` (`SETUP = 1`, po resecie) ROM bootujący (`$000000–$003FFF`, 16 KiB) jest bezpośrednio widoczny; naruszenie limitu lub uprawnień segmentu natychmiast zgłasza `BERR` (Bus Error, wektor 2 z pełną 14-bajtową ramką Group 0!).
- **Peryferia w przestrzeni I/O (`$FC0000–$FFFFFF` w kontekście IO):**
  - **2× VIA 6522:**
    - VIA 1 (COPS): komunikacja z klawiaturą, myszą, przyciskiem zasilania i zegarem RTC.
    - VIA 2 (Parallel Port): interfejs dysku twardego **ProFile** (5/10 MiB, protokół blokowy 532 B = 20 B tag + 512 B danych).
  - **Podsystem dyskietek I/O (6504 shared RAM `$FCC000–$FCC7FF`):** w MVP HLE protokołu komend w współdzielonej pamięci 2 KiB dla obrazów dyskietek `.dc42` / `.img` (400K Sony).
  - **SCC Zilog 8530:** dwa porty szeregowe (minimalna implementacja, jak w Macintoshu).
  - **Rejestr adresu wideo (`$FCE800`):** baza 32 KiB bufora ekranu w RAM.
- **Wideo:**
  - `720×364` monochromatyczny (1 bit/piksel, 90 bajtów/linię, 32 760 bajtów/klatkę, 60 Hz).
- **Audio:** prosty głośnik sterowany przez rejestr przesuwny VIA 1 / COPS.

---

## 2. Pliki do utworzenia

```text
src/Emulation/WpfApp4.Emu.Machines.AppleLisa/
  WpfApp4.Emu.Machines.AppleLisa.csproj
  AppleLisaProfile.cs
  LisaMmu.cs                    // 4 konteksty x 128 segmentów (SOR/SLR), translacja + wykrywanie BERR
  AppleLisaBus.cs               // IM68kBus + LisaMmu + dekodowanie VIA1/VIA2/SCC/FloppyRam/VideoLatch
  LisaVia6522.cs                // VIA 6522 (2 instancje: COPS i ProFile)
  LisaCopsHle.cs                // HLE COPS: klawiatura, mysz, RTC, soft-power
  LisaFloppyHle.cs              // Współdzielony bufor 2 KiB dla obrazów .dc42/.img (400K)
  LisaProFileDrive.cs           // Dysk twardy ProFile na VIA 2 (.raw/.profile, bloki 532 B)
  LisaVideo.cs                  // Render 720x364 mono + VSYNC 60 Hz
  AppleLisaMachine.cs           // Machine + IMachineFrameDisplay + migawki

src/Modules/WpfApp4.Modules.AppleLisa/
  WpfApp4.Modules.AppleLisa.csproj
  AppleLisaModule.cs
  Services/AppleLisaEmulatorSession.cs
  ViewModels/AppleLisaViewModel.cs
  Resources/AppleLisaTemplates.xaml

tests/Emulation/WpfApp4.Emu.Machines.AppleLisa.Tests/
  LisaMmuBerrTests.cs
  LisaVideoAndViaTests.cs
  LisaProFileAndFloppyTests.cs
  AppleLisaPerformanceTests.cs
```

---

## 3. Kroki wykonania (po kolei)

- [ ] **Krok 1 — `LisaMmu` i `AppleLisaBus` (kluczowy etap):**
  - Zaimplementuj tablicę `4 × 128` deskryptorów segmentów (`struct` bez alokacji), translację adresu logicznego 24-bit → fizycznego 21-bit (do 2 MiB RAM) oraz sprawdzanie typu (RO/RW/Stack-down/IO/Invalid).
  - Zweryfikuj integrację z `Cpu68000` przy `BERR`: przekroczenie limitu segmentu generuje wektor 2 z poprawnym adresem błędu w ramce Group 0.
  - Test: wszystkie typy segmentów (RO write → `BERR`, Stack growth → `BERR`, Setup mode → bezpośredni ROM).

- [ ] **Krok 2 — `LisaVideo` (720×364 mono) i dwie `LisaVia6522`:**
  - Zaimplementuj render `720×364` (90 B/linię) z adresu wybranego przez rejestr wideo do ARGB32 bez alokacji, plus VSYNC 60 Hz (IPL 1).
  - Podepnij `LisaCopsHle` do VIA 1 (odpowiedź na inicjalizację ROM, RTC, klawiatura, mysz).
  - Test: boot ROM widzi poprawny stan COPS i rysuje wzorzec testowy na ekranie.

- [ ] **Krok 3 — `LisaFloppyHle` i `LisaProFileDrive`:**
  - Zaimplementuj HLE współdzielonego RAM-u 2 KiB (`$FCC000`) dla odczytu/zapisu sektorów 512 B + 12 B tagów z obrazów `.dc42` (Disk Copy 4.2).
  - Zaimplementuj protokół równoległy dysku ProFile na VIA 2 (`READ`/`WRITE` bloku 532 B) z `IMediaHolder`, `MediaLocks` i `MediaFileVersion`.
  - Test: odczyt bloku 0 z obrazu ProFile i sektora 0 z obrazu `.dc42`.

- [ ] **Krok 4 — Moduł WPF, testy z ROM-em i weryfikacja MCP:**
  - Utwórz `WpfApp4.Modules.AppleLisa` (scoped DI, obsługa myszy, `FileDialogs.Show`, `Strings*.resx`, `appsettings.json`).
  - Test z opcjonalnym lokalnym ROM-em `roms/applelisa/boot_h.rom`: przejście autotestu POST Lisy (test RAM, MMU, VIA, wideo) do menu startowego.
  - Dodaj `AppleLisaPerformanceTests` (`0 B` alokacji, `// perf-reviewed`), checklistę, dokumentację, pełny build i weryfikację MCP.

## Pliki ROM i binarne do testów (ignorowane w git)

- **Katalog lokalny:** `roms/applelisa/` (automatycznie ignorowany przez regułę `**/roms/*` w `.gitignore`).
- **Co tu umieścić (tylko do lokalnej weryfikacji sprzętu):**
  - Zrzut Boot ROM z własnego sprzętu: `boot_h.rom` (wersja H, 16 KiB) oraz opcjonalnie ROM kontrolera I/O.
  - **Apple Lisa OS (3.1)** — oficjalnie udostępniony bezpłatnie do celów edukacyjnych i historycznych przez **Computer History Museum**: `https://computerhistory.org/blog/the-lisa-2-is-now-available/` (obrazy `.dc42` do weryfikacji bootowania, MMU i ProFile).
  - Dokumentacja i narzędzia diagnostyczne projektu open-source **LisaEm**: `https://github.com/arcanebyte/lisaem`.
- **Zasada:** pliki pozostają wyłącznie lokalnie w `roms/applelisa/` (git-ignored); testy bez ROM-u pomijają się czysto.

## Ograniczenia

- Emulacja COPS i dyskietek 6504 realizowana jako HLE (bez osobnego rdzenia 6504 w MVP).
- ROM-y Apple Lisa wymagane lokalnie w `roms/applelisa/` (nigdy w git).

## MCP

Sterowanie przez `machines_control`, `emulator_control` (`power_on`, `run`, `reset`, `debug_*`, `save_state`) oraz `emulator_media` (dyskietki `.dc42`/`.img`, dysk ProFile).

## Powiązane materiały

- [Indeks planów 68000](README.md)
- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
