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

- [x] **T08.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`. — _dowód: ODSTĘPSTWO: bez nowego modułu; SuperPET to dwa profile modułu PET (superpet-6809, superpet-6502), bo panel, nośniki, klawiatura i obraz są wspólne z 8032; testy w tests/Modules/WpfApp4.Modules.Pet.Tests (15/15)_
- [x] **T08.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała. — _dowód: kontrakty jak w PET; debugger w trybie 6809 pokazuje rejestry 6809, krok, pułapki i pamięć, a zamiast deasemblacji bajty (brak deasemblera w źródle i u dawcy); bez Joystick i Cartridge_
- [x] **T08.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`. — _dowód: wspólny widok bez code-behind; Pet_Debug6809 i Pet_SuperPetNotes w obu resx_
- [x] **T08.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem. — _dowód: okno banków, rejestry EFF8/EFFC/EFFE, ACIA 6551 (reset programowy wg karty R6551), klucz 6702 wg modelu VICE (brak karty katalogowej), generator ASCII/APL wybierany trybem i CA2; testy_

## MCP aplikacji

- [x] **T08.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane. — _dowód: machineId pet z profilami superpet-*; opis send_text w McpServerHostedService o profilu 6809 i ASCII w screenText_
- [x] **T08.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny. — _dowód: scenariusz MCP 25/25: menu, microBASIC z D80, print, PNG, save/load state, debugger 6809 z krokiem, 5 języków, profil 6502 z BASIC 4, D64 i kasetą; PET nadal 43/43_
- [x] **T08.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej). — _dowód: smoke.py: 13/13 maszyn, raport bez błędów (zrzuty poza repo)_

## Zamknięcie

- [x] **T08.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie. — _dowód: checklista: profile superpet-* i ograniczenia w platformSpecificTodo, wiersz w machines-roadmap.md, usunięty wpis superpet z futureMachinesFromWpfApp; validate OK_
- [x] **T08.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie). — _dowód: import_verify: build 0 ostrzeżeń, testy, checklista i brak ROM-ów w gicie OK_
- [x] **T08.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`. — _dowód: gałąź import/T08-superpet z commitami tylko tego zadania; w gicie nie ma ROM-ów ani dyskietek Waterloo_

## Specyficzne

- [x] **T08.19** Procesor 6809 z testami wektorowymi. — _dowód: WpfApp4.Emu.Cpu.M6809 z 28 plikami wektorów MAME (nie obejmują wszystkich kodów) i testami jednostkowymi; poprawione flagi LSR/ASR/ROR_
- [x] **T08.20** Przełączanie 6502/6809, ACIA 6551 i klucz 6702. — _dowód: przełączanie 6502/6809 w obie strony, ACIA 6551 i klucz 6702 pokryte testami; położenie przełącznika to wybór profilu_
