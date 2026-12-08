# Plan maszyny 06: Apple Lisa (`applelisa`)

## Cel i zakres

Implementacja komputera **Apple Lisa** (Lisa 2 / Macintosh XL, 68000 @ 5 MHz). Kluczową cechą wyróżniającą Lisę jest sprzętowe **MMU segmentowe** (128 segmentów × 128 KiB, 4 konteksty pamięci), ściśle sprzężone z obsługą wyjątków `Bus Error` (`BERR`) w `Cpu68000`.

**Zakres bieżącego MVP:** Lisa 2/5 z MMU, 68000, dwoma VIA i obrazem monochromatycznym. Napędy, COPS/klawiatura, SCC, audio, boot protocol i Widget nie są implementowane; nie udostępniamy formatów mediów ani nie twierdzimy, że system się uruchamia.

## Stan

- **Status:** `partial`
- **Aktualizacja:** `2026-12-08`
- **Korekta projektu sprzętowego:** MMU Lisa ma 4 konteksty × 128 segmentów, 17-bitowy offset i bazę fizyczną z SOR; typ/limit segmentu pochodzi z SLR. Magistrala musi tłumaczyć każdy transfer z FC i używać `ConsumeBusError`, bez płaskiej ścieżki RAM. I/O dekoduje się po translacji fizycznej. CPU taktowany jest z 20,37504 MHz / 4 = 5,09376 MHz; oba VIA mają oddzielne dzielniki. Wideo korzysta z latcha strony fizycznej, nie z MMU. Dyskietka ma 1 KiB shared RAM na dolnej linii bajtowej; jej HLE nie oznacza działającego napędu bez potwierdzonego handshake'u. ProFile raw-sector 512 B i obraz 532 B z tagami to różne formaty. Lisa 2/10 Widget wymaga odrębnej obsługi i pozostaje częściowy.

---

## 1. Specyfikacja sprzętowa (sztywna dla wykonawcy)

- **CPU:** `Cpu68000` @ 5,09376 MHz (20,37504 MHz master / 4).
- **Profile:** `lisa2-5` (512 KiB / 1 MiB RAM, stacja Sony 400K + dysk ProFile 5 MiB), `lisa2-10` (1 MiB RAM, wewnętrzny dysk Widget 10 MiB).
- **MMU segmentowe:** 4 konteksty × 128 segmentów; segment = logical >> 17, offset = logical & `$1FFFF`, fizyczna baza = `(SOR & $FFF) << 9`. FC 5/6 wybiera kontekst 0, FC 1 wybiera SEG1, FC 2 SEG2. SLR top nibble: 4 RO-stack, 5 RO, 6 RW-stack, 7 RW, 9 I/O, F special; pozostałe niepoprawne. Zwykły/I/O/special segment ma górny ekskluzywny limit `(0x100-limit)<<9`; stack ma dolny inkluzywny limit `(0xFF-limit)<<9` i rośnie w dół.
- **MMU setup i rejestry:** A14=0 wybiera special space, A14=1 translację kontekstu 0. I/O physical e008/e00a wybiera/odczytuje context, e00c/e00e drugi context, e010/e012 setup on/off. Special `$xx0000-$xx3FFF` to ROM; przy A15=1,A14=0 SLR jest pod `$xx8000`, SOR pod `$xx8008`, indeks A23..A17. MMU BERR musi być zgłaszany z adresem logicznym, kierunkiem i FC; test ramki CPU osobno weryfikuje Group 0.
- **Peryferia po translacji do przestrzeni fizycznej:**
-  **FDC shared RAM:** physical `$00C000-$00C7FF`, 1 KiB RAM widoczne na dolnej linii danych (odd byte addresses). Command/status handshake not claimed until verified.
-  **SCC 8530:** byte lanes `$00D241/$00D243/$00D245/$00D247`.
-  **VIA COPS:** `$00DD81 + 2n`; COPS raises IPL2 and uses CA1/CA2 handshake HLE.
-  **VIA Parallel:** `$00D901 + 8n`; IPL1. VIA2 clocks are divided by 5 vs master (CPU / 5), VIA1 by 10 (CPU × 4/10).
-  **CPU controls:** `$00E000-$00E01F`; video latch at `$00E800` (high-byte lane); video status/ack `$00F800`.
-  **MMU mapped I/O physical area:** `$00E008/$00E00A`, `$00E00C/$00E00E`, `$00E010/$00E012`; do not decode raw logical `$FCxxxx` as direct device addresses.
- **Wideo:**
- `720×364` monochromatyczny (1 bit/piksel, 90 bajtów/linię); page base = `(videoLatch & 0x3F) << 15`, physical RAM read, MSB first, set bit black. Vblank mask/ack `$E018/$E01A`, IPL1. Timing approximate, not cycle-exact.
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
  LisaFloppyHle.cs              // 1 KiB odd-lane shared RAM; no drive emulation without proven protocol
  LisaProFileDrive.cs           // deferred until VIA handshake is implemented and verified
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

- [x] **Krok 1 — `LisaMmu` i `AppleLisaBus` (MMU/BERR):**
  - Zaimplementuj tablicę `4 × 128` deskryptorów segmentów (`struct` bez alokacji), translację adresu logicznego 24-bit → fizycznego 21-bit (do 2 MiB RAM) oraz sprawdzanie typu (RO/RW/Stack-down/IO/Invalid).
  - Zweryfikuj integrację z `Cpu68000` przy `BERR`: przekroczenie limitu segmentu generuje wektor 2 z poprawnym adresem błędu w ramce Group 0.
  - Test: wszystkie typy segmentów (RO write → `BERR`, Stack growth → `BERR`, Setup mode → bezpośredni ROM).

- [x] **Krok 2 — `LisaVideo` (720×364 mono) i dwie `LisaVia6522` (częściowo):**
  - Zaimplementuj render `720×364` (90 B/linię) z adresu wybranego przez rejestr wideo do ARGB32 bez alokacji, plus VSYNC 60 Hz (IPL 1).
  - VIA i framebuffer są zaimplementowane; brak COPS HLE, keyboard/mouse oraz ROM boot testu. Vblank jest przybliżony.

- [ ] **Krok 3 — `LisaFloppyHle` i `LisaProFileDrive` (niezaimplementowany):**
  - Zaimplementuj HLE współdzielonego RAM-u 2 KiB (`$FCC000`) dla odczytu/zapisu sektorów 512 B + 12 B tagów z obrazów `.dc42` (Disk Copy 4.2).
  - Zaimplementuj protokół równoległy dysku ProFile na VIA 2 (`READ`/`WRITE` bloku 532 B) z `IMediaHolder`, `MediaLocks` i `MediaFileVersion`.
  - Test: odczyt bloku 0 z obrazu ProFile i sektora 0 z obrazu `.dc42`.

- [x] **Krok 4 — Moduł WPF, testy i weryfikacja MCP (częściowo):**
  - Scoped module, profile, localization, save state, registration and docs are implemented. The generic debugger remains limited to low 16-bit addresses.
  - A local 16 KiB ROM at `roms/applelisa/boot_h.rom` is optional and not distributed; frame stepping is disabled without it. POST/menu boot is not tested or claimed.
  - Machine and module tests cover MMU/BERR, video, snapshot and missing-ROM behavior. Parent verified runtime MCP with a temporary synthetic 16 KiB ROM: module load, profile switch, debugger (`PC=$001000`), `debug_step`, quicksave/quickload and screenshot succeeded. The synthetic ROM did not emulate Lisa POST or boot an operating system.

## Pliki ROM i binarne do testów (ignorowane w git)

- **Katalog lokalny:** `roms/applelisa/` (automatycznie ignorowany przez regułę `**/roms/*` w `.gitignore`).
- **Optional local firmware (not included):**
  - Zrzut Boot ROM z własnego sprzętu: `boot_h.rom` (wersja H, 16 KiB) oraz opcjonalnie ROM kontrolera I/O.
  - Place a legally obtained 16 KiB H boot ROM as `boot_h.rom` for local experimentation.
- **Zasada:** plik ROM pozostaje lokalny (`roms/applelisa/` jest ignorowany przez git); bez niego emulacja nie wykonuje CPU.

## Ograniczenia

- FDC physical shared-RAM lane is mapped only; floppy 6504 command/status protocol and disk media are absent.
- ProFile handshake/media, COPS, SCC, keyboard, sound, and Lisa 2/10 Widget are absent.
- ROM is optional for UI testing and required only to execute guest instructions.

## MCP

The generic `machines_control` and `emulator_control` contracts expose machine lifecycle, debugger, screenshots and save states. No `emulator_media` disk operation is available for Lisa.

## Powiązane materiały

- [Indeks planów 68000](README.md)
- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
