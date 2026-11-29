# T08 · SuperPET SP9000

- Poziom: trudne
- Zależy od: T07
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Pet/SuperPet*` i `Cpu/M6809` (ok. 700 linii). Testy: `SuperPetMachineTests.cs`, `M6809VectorTests.cs`.
Zadanie opcjonalne.

## Rozpoznanie

- [x] **T08.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: przeczytane SuperPet*, Cpu6809 i testy; użyte PetBus, klawiatura, IEEE-488, magnetofony, Cpu6502 i SerialHostEndpoint, bez kopii_
- [x] **T08.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: import_drift: z wpf-app nie nadpisano żadnego różniącego się pliku; nowe pliki to 6809 i SuperPet*_
- [x] **T08.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. — _dowód: rozmiary i CRC32 w README; pliki tylko w ignorowanym roms/superpet. Prawa: start na polecenie właściciela (2026-11-29, T08 po pytaniu o decyzję), wyłącznie lokalne testy jak w LICENSES.md wpf-app; licencja Waterloo nierozstrzygnięta_

## Rdzeń

- [x] **T08.04** Rdzeń SuperPET przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: WpfApp4.Emu.Cpu.M6809 i SuperPet* w WpfApp4.Emu.Machines.Pet, w slnx; bez nowych pakietów_
- [x] **T08.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: w PetBus i PetMachine tylko dodatki (drugi generator znaków, wspólne magnetofony); osobne commity; cała solucja zielona_
- [x] **T08.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: Cpu6809Tests, M6809VectorTests (28 plików wektorów MAME, MIT-0) i SuperPetMachineTests; pominięte wypisane w README_
- [x] **T08.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. — _dowód: menu Waterloo, microBASIC z D80 i print 6*7, start 5 języków, microPascal kompiluje plik z dyskietki; bez plików testy są pomijane_
- [x] **T08.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone po rdzeniu_

## Moduł i UI

- [ ] **T08.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`.
- [ ] **T08.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała.
- [ ] **T08.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`.
- [ ] **T08.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem.

## MCP aplikacji

- [ ] **T08.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane.
- [ ] **T08.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny.
- [ ] **T08.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej).

## Zamknięcie

- [ ] **T08.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie.
- [ ] **T08.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie).
- [ ] **T08.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`.

## Specyficzne

- [ ] **T08.19** Procesor 6809 z testami wektorowymi.
- [ ] **T08.20** Przełączanie 6502/6809, ACIA 6551 i klucz 6702.
