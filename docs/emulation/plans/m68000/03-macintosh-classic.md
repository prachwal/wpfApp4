# Plan maszyny 03: Apple Macintosh 128K / 512K / Plus (`macintosh`)

## Cel i zakres

Implementacja klasycznego **Apple Macintosh** (128K, 512K, Plus) z procesorem Motorola 68000 @ 7,8336 MHz. Jest to najczystsza sprzętowo maszyna z pełnym GUI: brak układów sprajtów i blittera — cały ekran `512×342` (1 bit/piksel) oraz dźwięk PWM są czytane wprost ze zwykłego RAM-u.

**Czego NIE robić w tej wersji (MVP):** brak sieci LocalTalk/AppleTalk na SCC, brak precyzyjnej emulacji analogowego napędu dyskietek na poziomie strumienia magnetycznego (w MVP najpierw poprawny kontroler IWM z obrazami `.dsk`/`.img` 400K/800K, a SCSI NCR 5380 dopiero jako opcjonalny krok dla Macintosh Plus).

## Stan

- **Status:** `plan`
- **Aktualizacja:** `2026-12-07`

---

## 1. Specyfikacja sprzętowa (sztywna dla wykonawcy)

- **CPU:** `Cpu68000` @ 7,8336 MHz.
- **Profile:** `mac-128k` (64 KiB ROM, 128 KiB RAM), `mac-512k` (64 KiB ROM, 512 KiB RAM), `mac-plus` (128 KiB ROM, 1–4 MiB RAM + SCSI).
- **Mapa pamięci (24-bit):**
  - **Overlay przy resecie (bit `VIA_A4 = 1`):** ROM jest mapowany od `$000000` (aby 68000 pobrał SSP i PC z ROM-u), a RAM przesunięty pod `$600000`. Po wyzerowaniu bitu `Overlay` przez ROM:
    - `$000000–$3FFFFF`: RAM (mirrorowany wg rozmiaru 128K/512K/1M/4M).
    - `$400000–$4FFFFF`: ROM (64 KiB lub 128 KiB, mirrorowany).
  - `$580000–$5FFFFF`: SCSI NCR 5380 (tylko `mac-plus`).
  - `$9FFFF8–$BFFFFF`: SCC Zilog 8530 (odczyt w `$9FFFF8..$9FFFFF`, zapis w `$BFFFF8..$BFFFFF`, co 2 bajty; kanały A/B + kwadratura myszy).
  - `$DFE1FF–$DFFFFF`: IWM (Integrated Woz Machine — kontroler stacji dyskietek 3,5").
  - `$EFE1FE–$EFFFFE`: **VIA 6522** (rejestry co `$200` bajtów: `$EFE1FE`, `$EFE3FE`, …, `$EFFFFE`):
    - Port A: `Overlay` (bit 4), wybór bufora ekranu (bit 6), głośność audio (bity 0–2), wybór strony dyskietki `SEL` (bit 5).
    - Port B: RTC/PRAM (bity 0–2: data, clock, enable), przycisk myszy (bit 3), sygnały myszy X2/Y2 (bity 4–5), włączenie audio (bit 7).
    - Przerwania VIA → IPL poziom 1 (VSYNC 60,15 Hz na CA1, zegar 1 Hz na CA2, Shift Register dla klawiatury).
- **Wideo:**
  - `512×342` (1 bit/piksel, `0` = biały, `1` = czarny), 64 bajty na linię, 21 888 bajtów na klatkę.
  - Adres bufora: `RamSize - 0x5900` (główny) lub `RamSize - 0xD900` (alternatywny, bit 6 portu A VIA).
  - Odświeżanie: 60,15 Hz (370 linii na klatkę: 342 widoczne + 28 VBLANK).
- **Audio:**
  - 370 bajtów na klatkę (1 próbka 8-bit unsigned na linię rastra = ~22 254 Hz) czytane spod `RamSize - 0x0300` (główny) lub `RamSize - 0x5F00` (alternatywny), skalowane głośnością z VIA (0–7) i resamplowane do `IAudioStreamSource` (44,1 kHz).
- **Klawiatura i mysz:**
  - Klawiatura: szeregowy protokół 8-bitowy przez rejestr przesuwny VIA (komendy Inquiry `0x10`, Instant `0x14`, Model `0x16`, Test `0x36`).
  - Mysz: impulsy kwadraturowe (SCC DCD A/B + VIA PB4/PB5) i przycisk (VIA PB3).

---

## 2. Pliki do utworzenia

```text
src/Emulation/WpfApp4.Emu.Machines.Macintosh/
  WpfApp4.Emu.Machines.Macintosh.csproj
  MacintoshProfile.cs
  MacintoshBus.cs               // IM68kBus + obsługa Overlay + dekodowanie VIA/SCC/IWM/SCSI
  MacVia6522.cs                 // VIA 6522 (porty A/B, timery T1/T2, Shift Register, PRAM/RTC)
  MacScc8530.cs                 // SCC 8530 (minimalny: przerwania myszy + kanały szeregowe)
  MacKeyboardMouse.cs           // Protokół klawiatury Mac i dekoder ruchów myszy
  MacVideoAudio.cs              // Render 512x342 mono + 22.25 kHz PWM audio + VSYNC 60.15 Hz
  MacIwmController.cs           // Kontroler IWM + kodowanie GCR dla obrazów .dsk/.img (400K/800K)
  MacScsi5380.cs                // Opcjonalny NCR 5380 dla profilu mac-plus (.hd/.hda)
  MacintoshMachine.cs           // Machine + IMachineFrameDisplay + IAudioStreamSource + migawki

src/Modules/WpfApp4.Modules.Macintosh/
  WpfApp4.Modules.Macintosh.csproj
  MacintoshModule.cs
  Services/MacintoshEmulatorSession.cs
  ViewModels/MacintoshViewModel.cs
  Resources/MacintoshTemplates.xaml

tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/
  MacintoshOverlayAndViaTests.cs
  MacVideoAudioTests.cs
  MacIwmGcrTests.cs
  MacintoshPerformanceTests.cs
```

---

## 3. Kroki wykonania (po kolei)

- [ ] **Krok 1 — Magistrala z trybem `Overlay` i `MacVia6522`:**
  - Zaimplementuj przełączanie `Overlay` (po resecie ROM pod `$000000`, po zapisie bitu 4 portu A VIA — RAM pod `$000000`).
  - Zaimplementuj `MacVia6522`: porty A/B, timery T1/T2, przerwania CA1 (VSYNC) i CA2 (1 Hz), Shift Register oraz 20-bajtowy PRAM/RTC.
  - Test: reset czyta wektory z ROM-u; zapis `VIA_A4 = 0` odsłania RAM pod `$000000`.

- [ ] **Krok 2 — `MacVideoAudio` (512×342 + audio 22,25 kHz):**
  - Zaimplementuj render 1-bitowego bufora z wybranego adresu ekranu do tablicy ARGB32 (zero alokacji) oraz generowanie próbek audio na linię rastra.
  - Co 370 linii zgłaszaj VSYNC na VIA CA1 (IPL 1).
  - Test: wzorzec `0xAA` w buforze ekranu daje naprzemienne czarno-białe piksele; głośność 0 daje ciszę.

- [ ] **Krok 3 — Klawiatura i mysz (`MacKeyboardMouse` + `MacScc8530`):**
  - Zaimplementuj komendy klawiatury Mac przez Shift Register VIA oraz impulsy kwadraturowe myszy przez SCC (IPL 2) i VIA PB3–PB5.
  - Test: zapytanie `Inquiry (0x10)` zwraca kod naciśniętego klawisza lub `0x7B` (Null).

- [ ] **Krok 4 — Stacja dyskietek `MacIwmController` (400K/800K `.dsk`/`.img`):**
  - Zaimplementuj konwersję sektorów 512 B ↔ strumień GCR 6-na-8 z sumami kontrolnymi dla obu stron dyskietki (80 ścieżek, strefy prędkości).
  - Podepnij `IMediaHolder`, `MediaLocks` i `MediaFileVersion`.
  - Test: zakodowanie i odczyt sektora 0 przez rejestry IWM zwraca identyczne 512 bajtów.

- [ ] **Krok 5 — (Opcjonalnie dla `mac-plus`) `MacScsi5380`:**
  - Podstawowe komendy SCSI-1 (`TEST UNIT READY`, `READ(6)`, `WRITE(6)`, `INQUIRY`, `READ CAPACITY`) na płaskim obrazie dysku `.hda`/`.img`.

- [ ] **Krok 6 — Moduł WPF, testy z ROM-em i weryfikacja:**
  - Zbuduj `WpfApp4.Modules.Macintosh` (scoped DI, obsługa myszy z widoku, `FileDialogs.Show`, `Strings*.resx`, `appsettings.json`).
  - Test z opcjonalnym lokalnym ROM-em `roms/macintosh/mac-plus.rom`: uruchamia się ekran z migającą dyskietką ze znakiem zapytania (`?`).
  - Dodaj `MacintoshPerformanceTests` (`0 B` alokacji, `// perf-reviewed`), checklistę, dokumentację, pełny build i test MCP.

## Pliki ROM i binarne do testów (ignorowane w git)

- **Katalog lokalny:** `roms/macintosh/` (automatycznie ignorowany przez regułę `**/roms/*` w `.gitignore`).
- **Co tu umieścić (tylko do lokalnej weryfikacji sprzętu):**
  - Zrzut ROM z własnego sprzętu: `mac-128k.rom` (64 KiB) lub `mac-plus.rom` (128 KiB, rewizja 3).
  - Obrazy dyskietek testowych 400K/800K (`.dsk`/`.img`), np. **System 6.0.8** (historyczne obrazy startowe udostępniane w archiwach retro, m.in. Internet Archive `archive.org`) oraz małe własne programy testowe 68000 weryfikujące bufor `512×342`, VIA i dźwięk.
  - Otwarte narzędzia diagnostyczne i dyski pomocnicze projektu **Mini vMac** (`https://www.gryphel.com/c/minivmac/`).
- **Zasada:** pliki pozostają wyłącznie lokalnie w `roms/macintosh/` (git-ignored); testy wymagające ROM-u pomijają się, gdy pliku brak.

## Ograniczenia

- Brak LocalTalk/AppleTalk w MVP.
- ROM-y Apple wymagane lokalnie w `roms/macintosh/` (nigdy w git).

## MCP

Sterowanie przez `machines_control`, `emulator_control` (`power_on`, `run`, `reset`, `debug_*`, `save_state`) oraz `emulator_media` (dyskietki `.dsk`/`.img`).

## Powiązane materiały

- [Indeks planów 68000](README.md)
- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
