# T07 · Commodore PET

- Poziom: trudne
- Zależy od: T05
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Pet` (ok. 3400 linii, IEEE-488 i CBM DOS) oraz `Devices/Pia6820`. Testy: `Pet*Tests.cs`.
ROM-y w `wpf-app/roms/pet` (2001-8, 2001-32, 4032, 8032, 8096). Według dokumentacji wpf-app odbiór wizualny i audio jest otwarty.

## Rozpoznanie

- [x] **T07.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: przeczytane źródła i testy; użyte istniejące Pia6820, Via6522, CassetteDeck, Crtc6545, D64Image, Cpu6502, IFloppyDrive; PET-owy D64Image i DirEntry nieprzeniesione_
- [x] **T07.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: import_drift przejrzany; z wpf-app nie nadpisano żadnego różniącego się pliku (CRTC przeniesiony z projektu CPC, nie z wpf-app)_
- [x] **T07.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. — _dowód: tabela rozmiarów i CRC32 w README rdzenia; komplet ROM-ów 5 modeli lokalnie w roms/pet (ignorowane przez git), brak blokad_

## Rdzeń

- [x] **T07.04** Rdzeń PET przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: src/Emulation/WpfApp4.Emu.Machines.Pet w WpfApp4.slnx, bez nowych pakietów_
- [x] **T07.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: osobne commity: CRTC + dodatki D64Image, kropki w nazwach CBM (poprawka błędu), taktowanie rejestru przesuwnego VIA (poprawka błędu); cała solucja zielona_
- [x] **T07.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: 63+ testów w WpfApp4.Emu.Machines.Pet.Tests; nieprzeniesione wypisane z powodem w README_
- [x] **T07.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. — _dowód: boot do READY na 2001-8, 2001-32, 4032, 8032, 8096; PRINT, SAVE/LOAD z D64 i kasety, TI, dźwięk CB2 na prawdziwych ROM-ach; bez roms/pet testy są pomijane_
- [x] **T07.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone po rdzeniu_

## Moduł i UI

- [ ] **T07.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`.
- [ ] **T07.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała.
- [ ] **T07.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`.
- [ ] **T07.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem.

## MCP aplikacji

- [ ] **T07.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane.
- [ ] **T07.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny.
- [ ] **T07.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej).

## Zamknięcie

- [ ] **T07.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie.
- [ ] **T07.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie).
- [ ] **T07.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`.

## Specyficzne

- [ ] **T07.19** Pięć modeli jako profile, w tym 80 kolumn (CRTC) i pamięć 8096.
- [ ] **T07.20** Magistrala IEEE-488 i stacje; obrazy dyskietek przez UI i MCP.
- [ ] **T07.21** Klawiatury graficzna i biznesowa.
- [ ] **T07.22** Odbiór wizualny i dźwiękowy na prawdziwych ROM-ach (w wpf-app niezamknięty).
