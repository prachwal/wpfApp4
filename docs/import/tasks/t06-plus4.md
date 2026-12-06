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

- [x] **T06.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`. — _dowód: src/Modules/WpfApp4.Modules.Plus4 w App:Modules i WpfApp4.csproj; 12 testów w tests/Modules/WpfApp4.Modules.Plus4.Tests_
- [x] **T06.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała. — _dowód: Plus4ViewModel: przez RasterMachineViewModel Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; do tego Expansion (disk-write), Joystick (porty 1 i 2) i Cartridge_
- [x] **T06.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`. — _dowód: szablon w słowniku zasobów bez code-behind, DynamicResource, klucze Plus4_* w obu resx; zrzut UI po polsku przejrzany_
- [x] **T06.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem. — _dowód: joysticki na liniach TED/klawiatury ($FD30/$FF08, wybór portu bitami 2 i 1) według dekodowania funkcji JOY w BASIC-u 3.5 ($BFC1, komentarz w teście rdzenia); test modułu GamepadAndRemoteJoystickAreSeenByBasicJoyOnTheirPorts odtwarza też zakłócanie klawiatury przez wychylony drążek; debugger pomija rejestry ACIA o odczycie ze skutkami ubocznymi_

## MCP aplikacji

- [x] **T06.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane. — _dowód: McpServerHostedService: plus4 w opisach machineId, expansionId (disk-write, porty joysticka) i send_text_
- [x] **T06.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny. — _dowód: run_p4.py w działającej aplikacji 29/29: start, send_text, zrzut, save/load state, debugger, joysticki widziane przez JOY(), profile C16 i C116, D64, kaseta (SAVE, LOAD, RUN), prawdziwy kartridż C16, dźwięk w WAV, NTSC; dodatkowo DSAVE/DLOAD i SYS 1525_
- [x] **T06.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej). — _dowód: smoke.py w działającej aplikacji: 12/12 maszyn startuje i daje zrzut ekranu; porównania z obrazami T00 nie robiłem_

## Zamknięcie

- [x] **T06.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie. — _dowód: emulation-checklist.ps1 new/set i validate OK (12 maszyn), wiersz w machines-roadmap.md; keyboardAndCommandBar partial dla plus4 i vic20 (brak F1-F8, C=, CTRL)_
- [x] **T06.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie). — _dowód: import_verify zielone na końcowym stanie: build bez ostrzeżeń, testy, checklista, brak ROM-ów w gicie_
- [x] **T06.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`. — _dowód: gałąź import/T06-plus4: commity rdzenia i modułu; bez plików z roms/_

## Specyficzne

- [x] **T06.19** TED 7360: obraz, dźwięk, timery, PAL i NTSC. — _dowód: TED 7360: Ted7360ModesTests i Ted7360SnapshotTests zielone (obraz, timery, PAL/NTSC); w aplikacji NTSC startuje, a WAV z TED ma niezerowe próbki; dźwięku z głośnika nie słuchałem_
- [x] **T06.20** Modele Plus/4, C16 i C116 jako osobne profile. — _dowód: pięć profili: plus4-pal, plus4-ntsc, c16-pal, c16-ntsc, c116-pal (Plus/4 64 KB z 3-plus-1, C16 i C116 16 KB); test EveryModelBoots_WithItsOwnRamAndVideoStandard_
- [x] **T06.21** TAP, D64, kartridże CRT i ROM. — _dowód: TAP, D64 i kartridż ROM sprawdzone na prawdziwym KERNAL-u (testy i MCP); CRT, mappery i pliki okien na obrazach syntetycznych w Plus4CartridgeTests i testach modułu_
- [x] **T06.22** ACIA 6551 i port użytkownika albo jawnie jako brak. — _dowód: ACIA 6551 i port użytkownika jawnie jako brak w UI: notka w panelu i platformSpecificTodo; rdzeń i test RS-232 przez KERNAL zostają_
