# Plan maszyny 03: Apple Macintosh 128K / 512K / Plus (`macintosh`)

## Cel i zakres

Implementacja pionowego MVP klasycznego **Apple Macintosh** (128K, 512K, Plus) z procesorem Motorola 68000 @ 7,8336 MHz. Obecny zakres obejmuje CPU, ROM overlay/alias, RAM, VIA i ekran `512×342` mono. Próbki audio są pobierane z RAM, ale host playback nie jest jeszcze podłączony.

**Granice MVP:** klawiatura, SCC/mysz, IWM/stacja dyskietek/nośniki, SCSI NCR 5380, LocalTalk/AppleTalk i bootowalna zgodność z ROM-em systemowym nie są zaimplementowane.

## Stan

- **Status:** `partial`
- **Aktualizacja:** `2026-12-08`

---

## 1. Specyfikacja sprzętowa (sztywna dla wykonawcy)

- **CPU:** `Cpu68000` @ 7,8336 MHz.
- **Profile:** `mac-128k` (64 KiB ROM, 128 KiB RAM), `mac-512k` (64 KiB ROM, 512 KiB RAM), `mac-plus` (128 KiB ROM, 1 MiB RAM in MVP; larger configurations and SCSI excluded).
- **Mapa pamięci (24-bit):**
  - Overlay udostępnia ROM pod `$000000–$00FFFF` przy resecie dla wektorów. Po wyłączeniu overlay RAM jest dekodowane pod `$000000–$3FFFFF` i mirrorowane wg rozmiaru. ROM alias `$400000–$4FFFFF` musi pozostać dostępny również podczas overlay.
  - SCC 8530: odczyt `$9FFFF8–$9FFFFF` wyłącznie even lane; zapis `$BFFFF8–$BFFFFF` wyłącznie odd lane. IWM: `$DFE1FF–$DFFFFF`, odd-byte accesses.
  - VIA 6522: `$EFE1FE–$EFFFFE`, rejestry w odbiciach co `$200` i even lane. PA4 overlay jest wyliczane z efektywnego stanu linii (`ORA & DDRA`, wejście z `PortAInput`); VIA taktowana zegarem CPU / 10. Linia PA3 wybiera stronę audio; PB7 jest mute. Nie traktuj PA0–2 jako skali głośności.
    - Przerwania VIA → IPL poziom 1 (VSYNC 60,15 Hz na CA1, zegar 1 Hz na CA2, Shift Register dla klawiatury).
- **Wideo:**
  - `512×342` (1 bit/piksel, `0` = biały, `1` = czarny), 64 bajty na linię, 21 888 bajtów na klatkę.
  - Adres bufora: modelowy offset w RAM; wybór strony ekranu należy do VIA i wymaga testu. Obraz w pamięci, bez kopii w emulacji.
  - Odświeżanie: 60,15 Hz (370 linii na klatkę: 342 widoczne + 28 VBLANK).
- **Audio:**
  - 370 słów na klatkę; próbki 8-bit pobierane z parzystych bajtów. PA3 wybiera stronę audio, PB7 wycisza. Nie implementuj skali PA0–2. W MVP można wystawić surowy bufor próbek; nie deklaruj DAC/PWM ani hostowego audio bez potwierdzenia i testu.
- **Klawiatura i mysz:**
  - Klawiatura: szeregowy protokół 8-bitowy przez rejestr przesuwny VIA (komendy Inquiry `0x10`, Instant `0x14`, Model `0x16`, Test `0x36`).
  - Mysz: impulsy kwadraturowe (SCC DCD A/B + VIA PB4/PB5) i przycisk (VIA PB3).

---

## 2. Pliki do utworzenia

```text
src/Emulation/WpfApp4.Emu.Machines.Macintosh/
  WpfApp4.Emu.Machines.Macintosh.csproj
  MacintoshProfile.cs
  MacintoshBus.cs               // IM68kBus + reset overlay, RAM/ROM i VIA lane
  MacViaClock.cs                // Współdzielony VIA 6522 taktowany przez /10 adapter
  MacVideoAudio.cs              // Render 512x342 mono + próbki RAM, bez obietnicy host playback
  MacintoshMachine.cs           // Machine + IMachineFrameDisplay + migawki

src/Modules/WpfApp4.Modules.Macintosh/
  WpfApp4.Modules.Macintosh.csproj
  MacintoshModule.cs
  Services/MacintoshEmulatorSession.cs
  ViewModels/MacintoshViewModel.cs
  Resources/MacintoshTemplates.xaml

tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/
  MacintoshOverlayAndViaTests.cs
  MacVideoAudioTests.cs
  MacintoshHardwareTests.cs
  MacintoshPerformanceTests.cs
```

---

## 3. Kroki wykonania (po kolei)

- [x] **Krok 1 — Magistrala z trybem `Overlay` i VIA:**
  - Zaimplementuj overlay, zachowując ROM alias `$400000`, oraz RAM mirroring profilu.
  - Użyj współdzielonego VIA 6522 z zegarem CPU / 10, o ile jego zależności pozostają jednokierunkowe. Nie oznaczaj nieużywanych funkcji VIA jako pełnych bez testów.
  - PA4 overlay wymaga wyjścia skonfigurowanego w DDRA; stan wejściowy jest pobierany z `PortAInput`.
  - Test: reset czyta wektory z ROM-u; zapis DDRA dla PA4, a następnie ORA=0 odsłania RAM pod `$000000`.

- [ ] **Krok 2 — wideo 512×342 i próbki audio (częściowo):**
  - Renderuj 1-bitowy bufor bez alokacji; próbki: 370 słów/klatkę, bajty parzyste, wybór PA3, mute PB7.
  - Render i ekstrakcja próbek są gotowe; VSYNC/CA1 pozostaje niezaimplementowane w obecnym pionowym MVP.
  - Test: wzorzec `0xAA` w buforze ekranu daje naprzemienne czarno-białe piksele; PB7 mute daje próbki zerowe. Testy mapowania sprawdzają ROM alias `$400000` w trakcie overlay i po nim oraz obsługę even lane VIA.

- [ ] **Krok 3 — Klawiatura i mysz (`MacKeyboardMouse` + `MacScc8530`):**
  - Zaimplementuj komendy klawiatury Mac przez Shift Register VIA oraz impulsy kwadraturowe myszy przez SCC (IPL 2) i VIA PB3–PB5.
  - Test: zapytanie `Inquiry (0x10)` zwraca kod naciśniętego klawisza lub `0x7B` (Null).

- [ ] **Krok 4 — IWM i nośniki (odłożone):** brak IWM, media, GCR/flux, `IMediaHolder`, `MediaLocks` i `MediaFileVersion` w obecnym MVP. Nie akceptujemy obrazów `.dsk`/`.img`; nie ma ścieżki bootowania systemu.

- [ ] **Krok 5 — (Opcjonalnie dla `mac-plus`) `MacScsi5380`:**
  - Podstawowe komendy SCSI-1 (`TEST UNIT READY`, `READ(6)`, `WRITE(6)`, `INQUIRY`, `READ CAPACITY`) na płaskim obrazie dysku `.hda`/`.img`.

- [x] **Moduł WPF i weryfikacja MVP:** scoped DI, standardowy raster view, lokalizacje, profiles, save states, debugger, runtime controller, checklist i dokumentacja.
  - Moduł nie obiecuje obsługi klawiatury, myszy, nośników ani uruchamiania systemu; opcjonalny test wymagałby firmware oraz kontrolera dyskietek, których MVP nie ma.
  - Release renderer benchmark best-of-5 wymaga 0 B alokacji; pełny build i MCP smoke pozostają do potwierdzenia przed commitem.

## Pliki ROM i binarne do testów (ignorowane w git)

- **Katalog lokalny:** `roms/macintosh/` (automatycznie ignorowany przez regułę `**/roms/*` w `.gitignore`).
- **Co tu umieścić (tylko lokalny firmware, bez obietnicy systemowego bootu):**
  - Zrzut ROM z własnego sprzętu: `mac-128k.rom` (64 KiB) lub `mac-plus.rom` (128 KiB, rewizja 3).
  - Obrazy dyskietek nie są wczytywane przez bieżący MVP.
- **Zasada:** pliki pozostają wyłącznie lokalnie w `roms/macintosh/` (git-ignored); testy wymagające ROM-u pomijają się, gdy pliku brak.

## Ograniczenia

- Brak klawiatury, SCC/myszy, LocalTalk/AppleTalk, IWM/nośników, SCSI NCR 5380 i bootowalnej zgodności z systemowym ROM-em.
- ROM-y Apple wymagane lokalnie w `roms/macintosh/` (nigdy w git).

## MCP

Sterowanie maszyną przez `machines_control` i `emulator_control` (`power_on`, `run`, `reset`, `debug_*`, `save_state`). `emulator_media` nie obsługuje Macintosh MVP, bo nie ma kontrolera nośników.

## Powiązane materiały

- [Indeks planów 68000](README.md)
- [Plan procesora Motorola 68000](../2026-12-07-cpu-m68000-plan.md)
