# T12 · IBM PC XT: karty i porty (część 1: Hercules, EGA, XT-IDE)

Status: **T12.01, T12.02, T12.03 zrobione w rdzeniu emulacji** (bez UI i bez MCP, tylko dodające zmiany).
Nie odhaczono `import_check` (robi użytkownik). Nie zrobiono T12.04–T12.10.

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
