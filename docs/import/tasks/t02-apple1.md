# T02 · Apple I

- Poziom: łatwe
- Zależy od: T01
- Blokada: brak

Źródło: `src/Emulation/Devices/WpfApp.Emu.Devices/Apple1` i `Pia6820` (ok. 600 linii). Testy: `Apple1Tests.cs`, `Apple1WozTests.cs`, `Apple1DisplayTests.cs`.
ROM-y w `wpf-app/roms/apple1`: `apple1-woz.rom`, `apple1-integer-basic.rom`, `apple1-minimonitor.rom`. wpfApp4 ma już font `apple1-2513.bin`.
Uwaga: moduł Atari ma własną klasę PIA; przed przeniesieniem `Pia6820` sprawdzić kolizję.

## Rozpoznanie

- [x] **T02.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: Przeczytane Apple1/*, Pia6820, Apple1Roms, PastePacer, FontSource, machine.json i testy; PIA, CassetteDeck, MemoryMapBuilder, Cpu6502, Disassembler6502 i dekoder 2513 to istniejące typy wpfApp4_
- [x] **T02.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: import_drift: Devices.C64 różni się w 5 plikach (m.in. TzxPulses), Cpu.Mos6502 w 2; zostają wersje wpfApp4, nic nie nadpisane_
- [x] **T02.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. (cofnięte: uzupełnienie dowodów po testach z PROM-em ACI i Krusaderem) — _dowód: roms/apple1 lokalnie, ignorowane: woz CRC A30B6AF5, integer-basic 52A2859F, 2513 D4CA329D; za zgodą właściciela pobrane z internetu: apple1-aci.rom 256 B CRC 11DA1692 (obie kostki PROM zgodne CRC i SHA1 z MAME a1cassette.cpp) i apple1-krusader.rom 4096 B CRC 6E774A4A (dolna połowa obrazu 8 KB identyczna z naszym Integer BASIC; licencja niejasna); źródła w roms/manifest.json, redystrybucji nie robimy_

## Rdzeń

- [x] **T02.04** Rdzeń Apple I przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: src/Emulation/WpfApp4.Emu.Machines.Apple1 dodany do WpfApp4.slnx, bez nowych pakietów_
- [x] **T02.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: commit 1a334da: PIA do Devices.C64, Apple1CharacterRom do Abstractions, Machine.RunInstruction; pełny dotnet test zielony, 0 ostrzeżeń_
- [x] **T02.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: Apple1MachineTests.cs; pominięte: Krusader i testy hosta AddEmulation (brak ROM-u i takiego hosta), Apple1PastePacer i PcTerminal.Paste (zastępuje je kolejka wejścia), Pia6820Tests (układ już był w wpfApp4, testy wymagają FluentAssertions)_
- [x] **T02.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. (cofnięte: uzupełnienie dowodów po testach z PROM-em ACI i Krusaderem) — _dowód: Apple1RealRomTests 38/38 bez pominięć: Woz, Integer BASIC z wklejonym listingiem, C100R zapis i odczyt przez WAV, Krusader edycja, asemblacja i uruchomienie_
- [x] **T02.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone po przeniesieniu rdzenia_

## Moduł i UI

- [x] **T02.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`. — _dowód: src/Modules/WpfApp4.Modules.Apple1 w App:Modules i WpfApp4.csproj (reference, _AppModuleProject, _Apple1Deps, build i publish); 23 testy w tests/Modules/WpfApp4.Modules.Apple1.Tests_
- [x] **T02.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała. — _dowód: Apple1ViewModel dziedziczy Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger z RasterMachineViewModel; bez joysticka i kartridża, bo oryginał ich nie miał_
- [x] **T02.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`. — _dowód: code-behind tylko InitializeComponent, DynamicResource, 32 klucze Apple1 w Strings.resx i Strings.pl.resx; zrzut UI po polsku przejrzany_
- [x] **T02.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem. — _dowód: Apple-1 Operation Manual (1976) w komentarzu ApplePiaTerminal; testy: wielkie litery i rubout, PB7 zajęty, RESET zachowuje ekran i RAM, CLEAR SCREEN czyści tylko obraz. Uproszczenie: odczyt komparatora ACI zwraca FF/00_

## MCP aplikacji

- [x] **T02.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane. — _dowód: McpServerHostedService: apple1 w opisach machineId, nowa akcja emulator_media tape_record, opis send_text (wklejanie, \f)_
- [x] **T02.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny. (cofnięte: uzupełnienie dowodów po testach z PROM-em ACI i Krusaderem) — _dowód: run_apple1.py 22/22 oraz run_apple_real.py w działającej aplikacji: C100R zapis i odczyt bloku przez taśmę, Krusader 1.3 asembluje i uruchamia program; ostrzeżenie o pamięci przy 4 KB i jego zniknięcie przy 16 KB sprawdzone na zrzutach (sprawdzenie przez drzewo UI było nieskuteczne, bo drzewo jest przycinane)_
- [x] **T02.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej). — _dowód: smoke.py: 8/8 maszyn; względem T00-baseline 5 PNG identycznych, C64 różni się fazą kursora (obejrzane); Konsola 6502 po refaktorze: run6502.py 10/10_

## Zamknięcie

- [x] **T02.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie. — _dowód: emulation-checklist.ps1 new/set i validate OK (8 maszyn), wiersz Apple I w machines-roadmap.md; telemetria partial z trzema pozycjami TODO_
- [x] **T02.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie). — _dowód: import_verify zielone na stanie końcowym: build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie_
- [x] **T02.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`. — _dowód: gałąź import/T02-apple1: commity 1a334da, 5b65aa0, 4ab11bd i commit modułu; bez plików z roms/; po poprawce zapisu nagrania przy wyłączeniu import_verify ponownie zielone_

## Specyficzne

- [x] **T02.19** Ekran 40x24 z fontem 2513 i migającym kursorem. — _dowód: 280x192 z 2513 (7x8), migający kursor '@'; zrzut UI i PNG przejrzane; bez ROM-u font Spleen 320x384 (test)_
- [x] **T02.20** Kaseta ACI (WAV) przez UI i `emulator_media`. — _dowód: Panel kasety w UI i emulator_media tape_load/play/record/stop/rewind/eject sprawdzone w działającej aplikacji; testy zapisu i odtworzenia WAV_
- [x] **T02.21** Wklejanie listingu; wybór ROM-u monitora i Integer BASIC. — _dowód: Wklej listing, Otwórz listing i send_text; listing BASIC wklejony przez MCP wypisał 1 4 9 16 25; profile apple1-woz, apple1-basic, apple1-minimonitor_
