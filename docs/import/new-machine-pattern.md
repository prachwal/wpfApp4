# Wzorzec nowej maszyny (na przykładzie Atari 800)

Skutek pominięcia: **B** build pada, **T** testy padają, **C** cicho (widać dopiero w aplikacji lub logu).
Numery linii z 2026-11-28; szukaj po `Atari800` / `atari800`.

## Projekty

| Co | Gdzie | Skutek |
| :--- | :--- | :---: |
| Rdzeń maszyny | `src/Emulation/WpfApp4.Emu.Machines.X/` | B |
| Moduł (`ProjectReference` na Abstractions, Emu.Abstractions, Emu.Runtime i rdzeń; `InternalsVisibleTo` dla testów) | `src/Modules/WpfApp4.Modules.X/` | B |
| Testy | `tests/Modules/WpfApp4.Modules.X.Tests/` | – |
| Wszystkie trzy w solucji; bez tego testy modułu nie są uruchamiane | `WpfApp4.slnx` | **C** |
| Wersje pakietów tylko centralnie | `Directory.Packages.props` | B |

## Rejestracja w aplikacji

| Co | Gdzie | Skutek |
| :--- | :--- | :---: |
| `ProjectReference` na moduł (`ReferenceOutputAssembly=false`, `Private=false`) | `src/WpfApp4/WpfApp4.csproj` ~61 | C |
| `_AppModuleProject` (kopiuje DLL modułu) | tamże ~95 | **C** |
| `_XDeps` = `WpfApp4.Emu.*.dll` z wyjścia modułu | tamże ~127 | **C** |
| `Copy` dla `$(OutDir)Modules\...` i osobno `$(PublishDir)Modules\...` | tamże ~144 i ~176 | **C** (publish osobno) |
| Wpis w `App:Modules:Entries` (auto-discovery i tak znajdzie DLL; wpis ustala kolejność i `Enabled`) | `src/WpfApp4/appsettings.json` ~70 | T |
| ID modułu na pulpicie `EmulatorModuleIds` | `src/Modules/WpfApp4.Modules.Home/ViewModels/HomeViewModel.cs` ~87 | **C** |
| ID w opisie `machineId` dwóch narzędzi MCP | `src/WpfApp4/Services/Mcp/McpServerHostedService.cs` ~469, ~482 | C |

## Moduł

- **Każda maszyna korzysta z jednej bazy cyklu życia, `MachineViewModelBase`** (`Abstractions`): zasilanie, start, pauza,
  nawigacja, wątek emulacji z pacingiem, timer prezentacji i zamykanie. Nie pisz własnego wątku ani pętli. Maszyna daje
  `StepLoopFrame`, dokładny `FramePeriodSeconds` (z zegara i liczby cykli, nie z całkowitej liczby klatek; jeśli stara się
  nie zmieniać w trakcie pętli, policz go w `PrepareLoop`), zaczepy dźwięku i `OnPoweringOn` / `OnPoweredOff` /
  `OnDisposing`. Prosta maszyna rastrowa dostaje to przez `RasterMachineViewModel`.
- **Ekran, zrzuty, WAV, debugger i zapisy stanu też są w bazie** (`MachineViewModelBase.Screen/.Recording/.Debugging/.States.cs`).
  Nie kopiuj ich: maszyna podaje źródło klatki (`TryCopyPublishedFrame`, `TryCopyFrameForCapture`), sesje implementują
  `IWavRecordingSession` i `IMachineDebugSession`, a dla stanów maszyna daje bajty i szybki stan oraz mówi w
  `TryReportStateFailure`, które wyjątki pokazać (pozostałe mają polecieć dalej). Różnice sprzętowe wyrażaj zaczepami
  (`HasSquarePixels`, `FiltersPhosphor`, `BlendsScreenshots`); nigdy nie wstawiaj pustego override tylko po to,
  żeby się zbudowało — tak raz po cichu zepsuł się debugger trzech maszyn.
- **Maszyna działa w tle** po wyjściu z widoku; zatrzymują się tylko obraz, dźwięk i dokładny pacing. Dźwięk włączaj
  wyłącznie przez zaczepy bazy (`StartAudio` woła ją tylko na ekranie). Odtwarzacz sterowany inaczej musi sprawdzać
  `IsOnScreen` i reagować na `OnScreenChanged` (wzór: `CbmViewModel`). Wszystko, co robisz w `OnPresentTick`, w tle nie
  działa, więc nie może to być coś, od czego zależy stan maszyny.
- Prosta maszyna z obrazem bitmapowym i CPU 6502: sesja implementuje `IRasterMachineSession`, ViewModel dziedziczy
  po `RasterMachineViewModel` (zasilanie, pętla, ekran, stany, PNG, debugger), a widokiem jest wspólny
  `RasterMachineView`; moduł daje tylko panel boczny w `Tag` (wzór: `Apple1Templates.xaml`).
  Krok na granicy instrukcji: `Machine.RunInstruction()`. Usługi opcjonalne w konstruktorze (np. schowek) muszą mieć
  wartość domyślną, bo `EmulationChecklistTests` rejestruje tylko część usług.
- Dźwięk w maszynie rastrowej: `WinMmPcmPlayer` z `Abstractions` (nie kopiuj odtwarzacza) i nadpisane
  `StartWavRecording` / `StopWavRecording` / `IsRecordingWav` (wzór: `Vic20ViewModel`).
- 8-bitowy Commodore: nie kopiuj modułu. Sesja dziedziczy po `CbmEmulatorSession` (projekt `WpfApp4.Emu.Cbm.Hosting`),
  a ViewModel po `CbmViewModel` (stacja, magnetofon, dźwięk, zapis stanu, debugger, klawisze nazwane; panel wstawia
  `CbmMediaCards`) albo po `CbmHomeViewModel`, gdy maszyna ma kartridż i porty joysticka (dodatkowo `CbmCartridgeCard`).
  Maszyna dostarcza ROM-y, profile, `Peek` i napisy z własnym prefiksem. Klawiatura z CTRL i C= implementuje
  `ICbmModifierKeys`; bez tego `send_text` odrzuca `{CTRL+x}` (wzór: PET).
- Test dyskowy czy taśmowy musi czyścić ekran przed `RUN` i sprawdzać bajty pliku: w źródle PET oczekiwany napis
  był na ekranie od wpisania programu i test przechodził mimo uszkodzonego `SAVE`.
- RS-232: rdzeń daje urządzenie `rs232` (`IConsoleEndpoint`: bajt wychodzący jako zdarzenie, `TryEnqueueInput`).
  Sesja ma `SerialSocket` i woła `Serve` w pętli emulacji, a ViewModel ma `SerialPortViewModel`
  (`IEmulatorSerialHost`) i widok `SerialPortCard`; `CbmViewModel` robi to za moduły Commodore. Urządzenie po drugiej
  stronie kabla to `ISerialPeripheral` + `ISerialPeripheralFactory` zarejestrowana w dowolnym module (wzór:
  `WpfApp4.Modules.SerialDevices`); napis nazwy z `NameKey` dodaj w obu resx.
  Panel i MCP (`serial_configure`) ustawiają format linii przez `IEmulatorSerialController.ConfigureSerial`, która
  zwraca false zamiast rzucać wyjątek; nowy port linii musi czytać `SerialSocket` z `Serve(ISerialMachinePort?)`,
  żeby `UsesLineSettings` było prawdziwe i notatka „tylko bajty” znikała.
- Wybór interfejsu w maszynie (C64: `serial_interface`): zmiana przebudowuje maszynę, więc gubi dysk, kasetę i kartridż wraz z
  niezapisanymi zmianami. Kartridż zajmujący port rozszerzeń (SwiftLink, Turbo232) odrzuca zapis i wczytanie stanu
  (`SaveStateRefusal` w `EmulatorViewModel`, przy zapisie i wczytaniu), tak jak kartridż gry.
- Klawisze bez znaku w terminalu (F1, trzymany CTRL): ViewModel implementuje `IConsoleKeyHandler`.
- Maszyna tekstowa: terminal `Emu.Abstractions.Terminal.TextScreen` (80x25) i `TextCellRenderer.Render`.
  Inny CPU niż 6502: sesja nadpisuje `CpuArchitecture` i `FormatRegisters`, ViewModel `DebuggerButtonText`.
- `XModule : IAppModule`: `Id`, `Name`, `Order`, `RegisterServices`, `GetNavigationItems`,
  `GetResourceDictionaryUris`, `RegisterCommands` (`nav.x`).
- `RegisterServices` musi rejestrować ViewModel także jako `IEmulatorRuntimeController`,
  inaczej MCP nie widzi maszyny (C; łapie to też `EmulationChecklistTests`).
- Wątek emulacji startuj tylko z `Application.Current?.Dispatcher`; dispatcher wątku testowego daje niestabilne testy.
- CPU 6502 działa plastrami cyklowymi: krok debuggera i breakpointy idą w pętli do `IsInstructionSliceContinuation == false`.
- Debugger nie może czytać rejestrów z efektami ubocznymi (np. odczyt danych konsoli zjada wejście).
- `Resources/XTemplates.xaml` z `DataTemplate` ViewModel → View (bez tego pusty ekran, C).
- `Views/XView.xaml.cs`: tylko `InitializeComponent()`.
- `MachineId` unikalny: MCP bierze pierwszy pasujący, a po nim zapisują się ustawienia profilu (C).
- Kontrakty: `src/WpfApp4.Abstractions/Services/IEmulatorRuntimeController.cs` i `EmulatorExtensionContracts.cs`
  (Capture, DisplayOptions, Speed, Joystick, Expansion, Microdrive, Cartridge, ProfileSelector, State, Debugger).
  Brak kontraktu = narzędzie MCP zwraca błąd dla tej operacji.

## Lokalizacja

`Nav_X` i klucze `X_*` w `Strings.resx` **i** `Strings.pl.resx`; brakujący klucz widać jako surową nazwę (C).

## Testy do uzupełnienia

- `tests/WpfApp4.Tests/ModuleLoaderTests.cs`: wiersz w `ExpectedModules` i lista kolejności ID.
- `tests/WpfApp4.Tests/ViewModelsTests.cs`: etykiety nawigacji PL i EN w kolejności `Order`.
- `tests/WpfApp4.Tests/DependencyInjectionTests.cs`: liczba modułów wpisana na sztywno.
- `tests/WpfApp4.Tests/EmulationChecklistTests.cs`: nie zmieniamy; pada, gdy checklista nie zgadza się z kontraktami.
- Testy modułu: rejestracja modułu oraz start na prawdziwym ROM-ie (pomijany, gdy brak pliku).

## ROM-y i prawdziwe oprogramowanie

- Przed zgłoszeniem braku ROM-u przeszukać lokalne kolekcje właściciela (nazwy i zawartość, nie tylko `wpf-app/roms`).
- Testy syntetyczne i własne firmware to za mało: w TRS-80 przeszły, a prawdziwy ROM i DOS wykryły 5 błędów
  (pamięć wideo, tempo pisania, szybkość dysku, znacznik katalogu, czas do pierwszego bajtu). Uruchomić ROM, nośnik
  i zapis/odczyt jego własnym kodem (np. CSAVE/CLOAD) przed zamknięciem zadania.

## MCP dla nośników bez kontraktu

Nowa funkcja użytkowa potrzebuje kontraktu w `EmulatorExtensionContracts.cs` i akcji w `McpServerHostedService`
(przykład: `IEmulatorProgramController` i `emulator_media` → `program_load`).

## Dokumentacja i weryfikacja

1. `pwsh -File scripts/emulation-checklist.ps1 new ...`, potem `set` po sprawdzeniu w kodzie.
2. Wiersz w `docs/emulation/machines-roadmap.md`.
3. Nowe pliki w `roms/`: `python scripts/rom-inventory.py`.
4. `import_verify`.
5. Przy działającej aplikacji: `python tools/import-mcp/smoke.py <katalog poza repo>`
   (maszyny bierze z checklisty, więc nowa wchodzi do regresji sama) i porównanie ze wzorcem.
