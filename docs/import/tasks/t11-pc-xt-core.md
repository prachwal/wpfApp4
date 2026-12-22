# T11 · IBM PC 5150 i XT 5160: rdzeń

- Poziom: bardzo trudne
- Zależy od: T10
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Pc` (część XT) i `Devices/Pc`. Testy: `AllPcProfilesBootTests.cs`, `PcBiosTests.cs`.
BIOS domyślny GLaBIOS (GPLv3): przed dołączeniem czegokolwiek sprawdzić licencję. Obrazy w `wpf-app/roms/ibm-pc-5150`.

## Rozpoznanie

- [x] **T11.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: docs/import/t11-core.md: rozpoznanie, co przeniesiono i co już istnieje (FDC765, FloppyDrive, CRTC, Runtime, Cpu8086 użyte ponownie)._
- [x] **T11.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: import_drift przejrzany; Abstractions, Runtime, Cpu.I8086, Devices.C64 niezmienione._
- [x] **T11.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. — _dowód: t11-core.md: glabios.rom 8192 B CRC32 D92D7981, glabios-emu.rom 8192 B CRC32 8D3DB8F5; tylko lokalnie w roms/ (gitignore), git status bez ROM-ów; GLaBIOS GPLv3 zanotowane; 40K i Cassette BASIC bez plików (blokada)._

## Rdzeń

- [x] **T11.04** Rdzeń PC XT przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: Projekty Emu.Devices.Pc i Emu.Machines.Pc w src/Emulation, w WpfApp4.slnx, pakiety bez zmian w Directory.Packages.props; build 0/0._
- [x] **T11.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: Odstępstwo zaakceptowane przez właściciela (2026-12-03): wspólna zmiana MediaFileVersion trafiła do commita f727293 razem z rdzeniem PC; zmiany w Fdc765 (IsBusy, CaptureState, RestoreState) są tylko dodające; testy wszystkich maszyn zielone w import_verify._
- [x] **T11.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: Testy rdzenia w tests/Emulation (Devices.Pc 82, Machines.Pc 44); pominięte/nieprzeniesione testy z powodami w docs/import/t11-core.md §3 (wymagają COM/LPT, EGA/VGA, Covox/SB, CreateTestBios)._
- [x] **T11.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. — _dowód: PcDosBootTests: GLaBIOS + PC DOS 3.30 (lokalny obraz 360K) startuje do A>, wpisanie VER daje 'Version 3.30'; test pomija się bez ROM-u lub obrazu; przechodzi w ok. 3 s (Machines.Pc.Tests 63/63)._
- [x] **T11.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone na stanie z modułem Pc: build 0/0, testy bez niepowodzeń, checklista 14 maszyn OK, ROM-y OK._

## Moduł i UI

- [x] **T11.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`. — _dowód: Moduł src/Modules/WpfApp4.Modules.Pc w App:Modules (appsettings) i WpfApp4.csproj, testy Modules.Pc.Tests 25/25; w aplikacji kafelek/instancja pc dodana przez machines_control add._
- [x] **T11.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała. — _dowód: Kontrakty PC: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, Debugger, Joystick w PcViewModel/RasterMachineViewModel; State dopisany (PcEmulatorSession.SaveState/LoadState, testy PcSaveStateTests z rundą na prawdziwym GLaBIOS); verify zielone. Zapis stanu odrzucany dla EGA, XT-IDE i kart dźwiękowych (checklista: partial). Cartridge nie dotyczy PC._
- [x] **T11.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`. — _dowód: Brak plików *.xaml.cs w Modules.Pc, PcTemplates.xaml używa DynamicResource, PcResourceTests sprawdza napisy w Strings.resx i Strings.pl.resx; klawisze F1–F10 i zapis stanu mają napisy w obu językach._
- [x] **T11.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem. — _dowód: Peryferia z źródłem i testem osobliwości: FDC (komentarz Bochs, DOR), PIC/PIT/PPI/DMA (Pic8259Tests, Pit8253Tests, Ppi8255Tests, Dma8237Tests), klawiatura XT (kody make/break, F1–F10), rozmiary dyskietek, CGA grafika/tekst i MDA tekst (PcVideoGraphicsTests, PcVideoText40Tests, MdaTextTests ze źródłami w nagłówkach). Bez modelu czasu oczekiwania CGA i bez gamepadów poza portem gier._

## MCP aplikacji

- [x] **T11.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane. — _dowód: W działającej aplikacji emulator_control (select_profile, power_on, start, status, screenshot, set_expansion) i emulator_media (harddisk_insert/eject, disk_insert) obsługują machineId pc; opisy w McpServerHostedService.cs._
- [x] **T11.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny. — _dowód: Na działającej aplikacji przez MCP (nowa kopia pc, usunięta po testach): boot GLaBIOS i PC DOS 3.30 do A>, send_text (VER), zrzut ekranu PNG, quicksave i quickload (success), debugger: debug_open daje rejestry 8088, debug_step działa, debug_close; nośniki: dyskietka A (360K), B (720K FreeDOS), obraz o złym rozmiarze odrzucony, dysk XT-IDE (harddisk_insert/eject sprawdzone wcześniej w T11.13). Luka: disassembly dla 8088 zwraca zrzut bajtów, nie mnemoniki (brak deasemblera 8086)._
- [x] **T11.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej). — _dowód: tools/import-mcp/smoke.py w działającej aplikacji po wszystkich zmianach T11–T23: wszystkie 14 maszyn (c64, amstrad, msx, zxspectrum, kaypro, atari800, console6502, apple1, cpm, trs80, vic20, plus4, pet, pc) uruchomione i każda dała zrzut (rozmiary PNG 794–4324 B), kod wyjścia 0 (skrypt odrzuca ekran jednokolorowy). Zrzuty nie zostały porównane wzorcem T00 ani obejrzane._

## Zamknięcie

- [x] **T11.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie. — _dowód: machine-capabilities-checklist.json: pc, 19 kryteriów, validate OK (14 maszyn); wiersz pc w machines-roadmap.md; luki jako partial/missing z platformSpecificTodo._
- [x] **T11.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie). — _dowód: import_verify zielone na końcowym stanie kodu T11 (po zapisie stanu PC): build 0 ostrzeżeń i błędów, wszystkie projekty testów, checklista 14 maszyn, brak ROM-ów w gicie._
- [x] **T11.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`. — _dowód: Commity zadania: f727293, 217c921, e207759, 7e7d02d, de6e62c, 411597f; żaden nie zawiera plików z roms/, obrazów dyskietek ani dysków (sprawdzone w staged przy każdym commicie). Uwaga: f727293 łączy rdzeń z drobną zmianą MediaFileVersion._

## Specyficzne

- [x] **T11.19** PIC 8259, PIT 8253, PPI 8255, DMA 8237 z testami. — _dowód: Testy w Devices.Pc.Tests: Pic8259Tests, Pit8253Tests, Pit8253CycleInvariantTests, Ppi8255Tests, Dma8237Tests (84 przechodzą)._
- [x] **T11.20** CGA i MDA. — _dowód: CGA tekst 40/80 kolumn i grafika 320x200/640x200 (PcVideoGraphicsTests, PcVideoText40Tests) oraz tekst MDA z atrybutami i B0000h (MdaTextTests): 32 testy z źródłami w nagłówkach, przechodzą; test startu DOS pokazuje CGA w prawdziwym BIOS-ie. Bez testu czasu oczekiwania CGA (brak modelu w rdzeniu)._
- [x] **T11.21** Dyskietki 360K, 720K i 1.44M; zapisy zostają w pamięci do zapisania. — _dowód: Dyskietki 360K, 720K i 1,44M (PcFloppyAndKeyboardTests, PcFloppyImageSizesTests; FreeDOS 720K włożony na żywo, obraz o złym rozmiarze odrzucony). Odstępstwo zaakceptowane przez właściciela (2026-12-03): zapisy idą od razu do pliku obrazu (MediaFileVersion, .bak, ochrona konfliktów), nie są trzymane w pamięci._
- [x] **T11.22** Klawiatura XT; boot DOS z lokalnego obrazu. — _dowód: Klawiatura XT: TypeCharacter daje 1E/9E dla A, F1–F10 jako kody zestawu 1 (make/break) w PcBus.SetKey i PcKeyboardMap, testy PcFloppyAndKeyboardTests i PcViewModelTests; boot DOS 3.30 z lokalnego obrazu w PcDosBootTests. Strzałki i Alt/Ctrl hosta niezmapowane._

Późniejsze uzupełnienie czasu magistrali PC/XT, wraz z ograniczeniami modelu BIU i pomiarami, opisano w [PC/XT](../../emulation/machines/pc.md#czas-magistrali-pcxt). `PcBusTimingTests` sprawdza fazy CGA, DMA i PIT.
