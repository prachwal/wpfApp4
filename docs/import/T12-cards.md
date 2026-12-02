# T12 · IBM PC XT: karty i porty (część 1: Hercules, EGA, XT-IDE)

Status: **T12.01–T12.03 zrobione w rdzeniu (część 1)**; **T12.04 zrobione (część 2)**; **T12.06 częściowo** (port gier tak, kaseta WAV nie);
**T12.05 nie zrobione**. T12.07 i T12.08 częściowo (karty w module i MCP, checklista). T12.09 i T12.10 nie wykonane.
Nie odhaczono `import_check` (robi użytkownik). Część 2 opisano niżej.

Źródło (wpf-app, tylko odczyt): `src/Emulation/Machines/WpfApp.Emu.Machines/Pc/` (`PcBus.cs`, `PcVideo.cs`,
`EgaAdapter.cs`, `PcMachine.cs`, `PcSwitches.cs`) i `src/Emulation/Devices/WpfApp.Emu.Devices/Hdd/`
(`XtIdeController.cs`, `HardDisk.cs`). Testy źródłowe: `test/Emulation/WpfApp.Emu.Tests/Machines/MdaHerculesAdapterTests.cs`,
`EgaAdapterTests.cs`, `Devices/HardDiskTests.cs`.

## Co przeniesiono

| Karta | Kod w wpfApp4 | Testy w wpfApp4 (`tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests`) |
|---|---|---|
| T12.01 Hercules (`CardIds.Hercules`) | `PcBus` (B0000h–B7FFFh, 3BFh, 3B8h mask 0x2F, 3BAh bit 7), `PcHardware.HerculesAdapter`, `PcSwitches.Sw1` (bity 4–5 = 11) | `HerculesAdapterTests.cs`: 5 testów (tekst i bramka banku, grafika 720x348 z przeplotem, MDA ignoruje Hercules, SW1) |
| T12.02 EGA z option ROM (`CardIds.Ega`) | `EgaAdapter.cs` (kopia 1:1, tylko namespace i `[SuppressMessage]` dla CA1716 na `In`), `PcBus` (A0000h–BFFFFh, porty 3C0h–3CFh/3D4h/3D5h/3DAh przez `IPortMapped`, ROM C0000h tylko do odczytu), `PcMachine.Create(..., egaOptionRom)` z walidacją 55 AA i długością 512 B–32 KiB, `PcHardware.EgaAdapter` | `EgaAdapterTests.cs`: 8 testów (bez karty brak portów, sekwencer przez porty, aperture tekstowy, zapis planarny i mapa odczytu, SW1 = 00 z ROM-em, ROM w C0000h, zły nagłówek, ROM bez karty) |
| T12.03 XT-IDE i obraz dysku (`CardIds.Hdc`) | `XtIdeController.cs` (kopia, `Drive` = `HardDrive` „C:”), `HardDiskImage.cs` (`IHardDiskImage`, `RawHardDiskImage`: geometria z rozmiaru, odczyt/zapis sektorów), `PcBus` (porty 300h–30Eh i 506h, option ROM 8 KiB w C8000h–E0000h), `PcMachine.Create(..., xtIdeRom)`, `PcHardware.XtIde`/`XtIdeRomAddress` | `XtIdeControllerTests.cs`: 13 testów (brak portów bez karty, 506h = status, IDENTIFY, odczyt CHS w porządku słów, zapis LBA do pliku, zapis do obrazu tylko do odczytu, poza obrazem, bez nośnika, nieznana komenda, ROM w C8000h, zły adres okna, ROM bez karty, prawdziwy ROM XT-IDE) |

Wszystkie karty mają zasoby zgodne z katalogiem `WpfApp4.Emu.Machines.Pc.Configuration` (`PcCards`): Hercules i EGA na
ISA8 w grupie `video`, XT-IDE na 300h–30Eh i 506h z zworką `rom` (domyślnie C8000h, okno 8 KiB). Katalogu nie zmieniano.

## Odchylenia od źródła

- **Hercules**: wpf-app miał Hercules w `PcVideo` już wcześniej; wpfApp4 `PcVideo` był identyczny, więc przeniesiono tylko
  wiązanie w magistrali. `PcHardware.HerculesAdapter` jest nową flagą (nie zastępuje `MdaAdapter`).
- **EGA**: wpf-app `PcMachine.Create` przyjmuje `ReadOnlyMemory<byte>?`; w wpfApp4 jest `ReadOnlyMemory<byte>` z
  `default` (spójnie z `PcMachine.Create`). Walidacja option ROM-u przeniesiona z wpf-app 1:1.
- **XT-IDE**: pominięto `IHardDrive` (interfejs GUI) i `HardDriveSet` (`IDevice` z listą dysków). Dysk C: to
  `XtIdeController.Drive` (`HardDrive`) i urządzenie `"hdc"` w słowniku `BuiltMachine.Devices`. `HardDrive.Insert(path)`
  jest w kodzie, ale **nie wolno go wołać z sesji bez `MediaLocks`**: sesja (T12.07 / T12 część 2) musi zaimplementować
  `IMediaHolder` i wstawiać nośnik pod `MediaLocks.Sync` po `MediaLocks.Claim` (AGENTS.md). Brak takiej sesji w tym kroku.
- `PcBus` ma teraz opcjonalne parametry na końcu konstruktora (`herculesAdapterPresent`, `egaAdapterPresent`,
  `egaBiosRom`, `xtIdePresent`, `xtIdeRom`, `xtIdeRomAddress`), domyślnie wyłączone, więc dotychczasowe wywołania działają.

## Czego nie ma (świadomie)

- **EGA: testy z oryginalnym BIOS-em EGA** (`EgaOptionRom_ShouldInitializeMode10...` w wpf-app) nie przeniesione: lokalnie
  nie ma prawdziwego option ROM-u EGA. `E:\emulators\cpu-vibe-011\...\Roms\ega8x14.bin` to 3584-bajtowy font 8x14
  (bez sygnatury 55 AA), więc nie nadaje się. Testy używają syntetycznego nagłówka 55 AA. Do dopisania, gdy będzie ROM.
- **EGA: tryby tekstowe 80x25 z BIOS-em** i `VgaAdapter`/`McgaAdapter` nie są częścią T12.02.
- **XT-IDE: boot do C:** nie sprawdzony (wymaga obrazu z systemem DOS na dysku 10 MB; lokalnie są tylko dyskietki
  1,44 MB i 720 KB). Test `IbmPc5150_XtIdeRom_ShouldDetectHardDiskAndBootItsSector` z wpf-app nie przeniesiony.
- **Hercules/EGA/XT-IDE w UI i MCP** (T12.07), checklista i roadmapa (T12.08) — nie ruszane, bo maszyna nie jest jeszcze
  wpięta w aplikację (checklist nie ma wiersza `pc`).
- **Wait states, odświeżanie DRAM, timing CGA** — nadal poza zakresem (jak w T11).

## Wydajność (AGENTS.md)

- Zmienione ścieżki gorące: `PcBus.ReadMemory/WriteMemory/In/Out/Advance`, `EgaAdapter`, `XtIdeController`.
  Dodano gałęzie na flagach i null-checkach; zero alokacji (brak LINQ, closure, stringów na dostępie).
- Przed/po **nie zmierzono** tym samym sposobem (w tym kroku nie ma działającego benchmarku z poprzednią wersją).
  Oznaczono `// perf-todo` w `PcBus`, `EgaAdapter.cs`, `XtIdeController.cs`. Przy T12.07 zrobić test
  `PcBusPerformance` w Release i wpisać liczby do komentarza.

## Skąd boot i testy

- Testy PC: `dotnet test tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests` → 35 zaliczonych, 0 pominiętych, 0 niepowodzeń
  (9 wcześniejszych + 5 Hercules + 8 EGA + 13 XT-IDE). Test z prawdziwym ROM-em XT-IDE **nie był pominięty**, bo plik
  jest lokalny.
- ROM XT-IDE: `roms/ibm-pc-5150/XTIDE_UNIVERSAL_BIOS_r625_XT_300H.ROM`, skopiowany z
  `E:\emulators\cpu-vibe-011\src\CpuVibe.IbmPc5150.Isa.XtIde\Roms\` (8192 B). Plik jest w `.gitignore` (`**/roms/*`),
  `git check-ignore` to potwierdza. Nie dodawać do gita. Licencja XTIDE jest w tym samym katalogu źródłowym.
- ROM-y GLaBIOS: bez zmian (`roms/ibm-pc-5150/ibm-pc-5150-glabios.rom`).

## Część 2: dźwięk, Covox, port gier (T12.04, T12.06 częściowo)

Źródło (wpf-app, tylko odczyt): `Devices/WpfApp.Emu.Devices/Pc/` (`SoundBlaster.cs`, `Covox.cs`, `ParallelPort.cs`, `PcGamePort.cs`)
i `Machines/.../Pc/PcBus.cs` (wiązanie DMA SB, `ReadSamples`). AdLib: istniejący `WpfApp4.Emu.Music.AdLib` (`AdLibOpl2`), nie kopiowano;
Sound Blaster dziedziczy po nim tak jak w wpf-app.

| Karta | Gdzie w wpfApp4 | Zachowanie / testy |
|---|---|---|
| Głośnik (zawsze) | `PcSpeakerSound` (Devices.Pc), `PcBus.ReadSamples` | fala prostokątna z kanału 2 PIT przy bramce i bicie danych portu B, próbkowana w taktach emulacji (44 100 Hz); test: ~200 zmian znaku w 0,1 s dla 1 kHz i cisza przy bicie danych = 0 |
| AdLib (`adlib`) | `PcBus` (AdLibOpl2 pod 388h/389h) | status 06h, bez karty 388h = FFh |
| Sound Blaster 2.0 (`sb`) | `SoundBlaster.cs`, `PcBus.SoundBlasterDma` | 220h, IRQ 7, DMA 1 (zworki domyślne z `PcCards.SoundBlaster`); reset DSP daje AAh; odtworzenie bloku single-cycle z DMA 1 zgłasza IRQ; zapis do DSP odrzucany w oknie zajętości (test czeka jak sterownik) |
| Covox (`parallel-covox`) | `Covox.cs`, `PcBus` (zapis na 378h) | bajt z LPT1 jest napięciem DAC; 80h = 0 V (cisza); LPT1 obecny razem z Covox |
| Port gier (`game-joystick`) | `PcGamePort.cs` (IPortMapped, 201h) | przyciski aktywne niskim, bity 4–7 = 1 gdy puszczone; osie RC: bity 0–3 = 1 przez czas ładowania po zapisie; zwarcie do masy = 0; bez karty 201h = FFh |

### Model i MCP

- Każda karta jest w `ExpansionDefinition` (`PcExpansions`) z identyfikatorem z katalogu (`CardIds.AdLib`, `CardIds.SoundBlaster`,
  `AttachmentIds.ParallelCovox`, `AttachmentIds.GameJoystick`) i `ResetsMachine: true`. Stan kart to flagi w `PcHardware`, nie nowy model.
- `adlib` jest odrzucany (`UnavailableReasonKey`), gdy włożony jest `sb`: Sound Blaster ma własny OPL2 pod tym samym 388h.
- Joystick: `PcViewModel` implementuje `IEmulatorJoystickController` (port 1, tylko gdy włożony `game-joystick`); stan trzymany w sesji,
  przeżywa przebudowę maszyny i zerowany przy wyjęciu karty.
- Dźwięk: sesja wystawia `ReadAudioSamples`/`AudioSampleRate` (44 100 Hz), ViewModel gra przez `WinMmPcmPlayer` z ustawieniami
  dźwięku (głośność, wyciszenie) i nagrywa WAV przez `IWavRecordingSession` (ten sam kontrakt co CPC, Atari).
- Brak nowego kontraktu w `EmulatorExtensionContracts.cs`: funkcje idą przez istniejące kontrakty (`IEmulatorExpansionController`,
  `IEmulatorJoystickController`, `IEmulatorCaptureController`).

### Odchylenia od źródła

- wpf-app miał `ISpeakerSource` (host sam syntezuje). Tu głośnik próbkuje się w wątku emulacji i miksuje do strumienia magistrali;
  `PcSpeaker` nadal implementuje `ISpeakerSource`.
- Konfiguracja SB (port 220h, IRQ 7, DMA 1) jest stała. Katalog ma zworki port/IRQ/DMA, ale ustawienia per kopia wchodzą z K4–K6.
- Covox nie jest osobną kartą w katalogu: to załącznik `parallel-covox` na LPT1 (tak jak w `PcAttachments`). Wpięcie Covox
  tworzy też LPT1 (378h), bo zatrzask danych jest na LPT1; drukarki na LPT1 jeszcze nie ma.
- Brak wypełniania bufora przed startem (jak wpf-app `PrefillSamples`, 100 ms): przy niedoborze możliwe trzaski.
- SB: testowany tylko tryb single-cycle (14h). Tryby auto-init (1Ch/90h) i 16-bit, ADPCM, nagrywanie nie są przeniesione/testowane.

### Wydajność (Release, 10 M taktów, `PcSoundCardsTests.SoundCards_ShouldNotAllocateWhileAdvancing`)

- Baza (HEAD, bez próbkowania głośnika): 0,3–0,5 ms, 648 B.
- Karty wyłączone, głośnik gra: 1,5–2,5 ms; ok. 1,2 ms ponad bazę, czyli ok. 0,1% czasu CPU (CPU krokuje ok. 10 M taktów/s).
- Karty włączone (SB + Covox + port gier): 114–192 ms, głównie synteza OPL2 z `Emu.Music.AdLib`, nie nowy kod.
- Alokacje w `Advance`: 40 B na 10 M taktów (bufor głośnika 4096 próbek, potem wzrost geometryczny).

### Testy

- `Emu.Devices.Pc.Tests`: 82/82. `Emu.Machines.Pc.Tests`: 55/55 (nowe: `PcSoundCardsTests`, 13 testów). `Modules.Pc.Tests`: 33/33
  (nowe: `PcSoundCardsModuleTests`, 7 testów; test listy rozszerzeń zaktualizowany o cztery nowe karty).
- Testy na prawdziwych ROM-ach: bez zmian (lokalne, pomijane bez pliku).

### Czego NIE zrobiono (i dlaczego)

- **T12.05 COM1 z myszą Microsoft i LPT1 z drukarką**: nie zrobiono. Port szeregowy (Uart8250 z wpf-app) trzeba wiązać z
  `ISerialMachinePort`/`SerialSocket` (w wpfApp4 nie ma jeszcze wiązania PC), mysz wymaga nowego wejścia z MCP, a drukarka przez
  `Emu.Devices.Printers` (wymaga panelu drukarki i zgody użytkownika na dostęp do hosta). Zakres za duży na tę partię.
- **T12.06 kaseta WAV**: nie zrobiono (wpf-app `Devices/Cassette` ~1000 linii, plus bity PPI i MCP `emulator_media`).
- **T12.07 weryfikacja w działającej aplikacji**: karty są w module i w MCP przez istniejące kontrakty, ale nie sprawdzono ich w
  uruchomionej aplikacji (zgodnie z poleceniem, MCP `wpfapp4-runtime` nie był używany).
- **T12.09 `import_verify`** i **T12.10 regresja MCP wszystkich maszyn**: nie wykonano (poza zakresem tego zadania).
- `import_check`: nie odhaczono.
