# T06 · Commodore Plus/4, C16, C116

- Poziom: średnie
- Zależy od: T05
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Plus4` (ok. 1700 linii, TED 7360 w środku). Testy: `Plus4*Tests.cs`.
ROM-y w `wpf-app/roms/plus4` (BASIC, KERNAL PAL i NTSC, 3+1).

## Rozpoznanie

- [x] **T06.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: Przeczytane Plus4* i Ted7360 (13 plików, 1700 linii) oraz testy; nowe tylko Plus4* i TED; TapDeckBase, CbmIecBus, C64DiskDrive (LoadLayout.Plus4), Cbm1541DriveMachine, SerialHostEndpoint, Cpu6502 i IC64KeyMatrix to istniejące typy wpfApp4_
- [x] **T06.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: import_drift (przy T05, kod wspólny od tego czasu tylko dodający): różne pozostają TzxPulses, CiaPair, VicIILiveFrameCapture, MatrixKeyboard, Wd1793, Pia6820, Mos6581Sid, C64Machine, C64Cycle*, D64Image, Cpu6502; zostają wersje wpfApp4_
- [x] **T06.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. — _dowód: roms/plus4 (ignorowane, w manifest.json ze źródłem zimmers.net), po 16384 B: BASIC 318006-01 CRC 74EAAE87; KERNAL PAL 318005-05 CRC 70295038; KERNAL NTSC 318004-05 CRC 71C07BD4; 3+1 317053-01 CRC 4FD1D8CB i 317054-01 CRC 109DE2FC; Exact 1541 wymaga ROM-u napędu; kopie lokalne, redystrybucji nie robimy_

## Rdzeń

- [x] **T06.04** Rdzeń Plus/4 przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: src/Emulation/WpfApp4.Emu.Machines.Plus4 w WpfApp4.slnx, bez nowych pakietów; pominięty Plus4MachineConfigExtensions (tylko dla projektanta konfiguracji, T17)_
- [x] **T06.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: żaden projekt w src/ współdzielony nie zmieniony; w testach VIC-20 do Should.cs dodane trzy asercje (plik linkowany do testów Plus/4); cały dotnet test zielony_
- [x] **T06.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: tests/Emulation/WpfApp4.Emu.Machines.Plus4.Tests: 63 zielone, 1 Skip (brak nuclear_tension.tap w lokalnych kolekcjach); połowa VIC-20 z Vic20Plus4SnapshotTests pominięta, bo weszła w T05; ciche return na brak plików zamienione na Skip_
- [x] **T06.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. — _dowód: uruchomione i zielone na prawdziwych ROM-ach: start Plus/4 (60671 B), C16 i C116 (12277 B), PRINT 6*7, SAVE/LOAD na D64 i taśmie, PRG z dźwiękiem, kartridż C16 Strange Odyssey, RS-232 przez KERNAL, JOY() w BASIC-u_
- [x] **T06.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone po przeniesieniu rdzenia, przed pracą nad UI_

## Moduł i UI

- [ ] **T06.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`.
- [ ] **T06.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała.
- [ ] **T06.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`.
- [ ] **T06.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem.

## MCP aplikacji

- [ ] **T06.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane.
- [ ] **T06.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny.
- [ ] **T06.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej).

## Zamknięcie

- [ ] **T06.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie.
- [ ] **T06.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie).
- [ ] **T06.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`.

## Specyficzne

- [ ] **T06.19** TED 7360: obraz, dźwięk, timery, PAL i NTSC.
- [ ] **T06.20** Modele Plus/4, C16 i C116 jako osobne profile.
- [ ] **T06.21** TAP, D64, kartridże CRT i ROM.
- [ ] **T06.22** ACIA 6551 i port użytkownika albo jawnie jako brak.
