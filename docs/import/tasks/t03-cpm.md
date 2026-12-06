# T03 · CP/M 8080 i Z80

- Poziom: łatwe
- Zależy od: T01
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Cpm` i `Programs` (ok. 960 linii), procesor `Cpu/I8080` (ok. 310 linii). Testy: `CpmMachineTests.cs`, `CpmBdosTests.cs`, `CpmMachineConformanceTests.cs`.
Z80 w wpfApp4 różni się od wpf-app w 11 plikach (m.in. hak fetch dla ZX): używamy wersji wpfApp4.

## Rozpoznanie

- [x] **T03.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: Przeczytane Cpu8080, CpmBdos, CpmMachineFactory, CpmPrograms, machine.json i testy; Z80, DisassemblerZ80, MemoryMapBuilder, TrapTable, TextScreen i wspólny ekran to istniejące typy wpfApp4. CCP w wpf-app wypisywał tylko A>, interpreter napisany tutaj_
- [x] **T03.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: import_drift: Cpu.Z80 różni się w 11 plikach (hak fetch ZX), zostaje wersja wpfApp4, nic nie nadpisane_
- [x] **T03.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. — _dowód: ROM-y niepotrzebne (BDOS i CCP po stronie hosta); lokalne testy w ignorowanym roms/cpm: DIAG8080.COM 4180 B CRC 0919FC50 (public domain), zexdoc.com 8704 B CRC A610193A (GPL-2.0); wpisane w roms/manifest.json_

## Rdzeń

- [x] **T03.04** Rdzeń CP/M przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: WpfApp4.Emu.Cpu.I8080 i WpfApp4.Emu.Machines.Cpm w WpfApp4.slnx, bez nowych pakietów; licencja MIT 8080 kopiowana do licenses/_
- [x] **T03.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: commit 53794e7: TextScreen (z tabulatorem) i TextCellRenderer do kodu wspólnego, CPU i rejestry debuggera z sesji; testy Konsoli 6502 15+16 i cały zestaw zielone_
- [x] **T03.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: 39 testów 8080 (bez FluentAssertions/Moq), testy CP/M przepisane na prawdziwe CPU; pominięte: SingleStep8080ViaZ80 (wektory JSON poza repo), 8080EXM (brak binarki), ZEXALL (nieuruchamiany), testy hosta AddEmulation i CpmProgramSelection (brak takiego hosta)_
- [x] **T03.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. — _dowód: ROM-u nie ma; boot do A> i polecenia DIR/TYPE/HELP w testach, DIAG8080 (prawdziwy program) wypisuje WSZYSTKIE TESTY ZALICZONE, pomijany bez pliku_
- [x] **T03.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone; uwaga: bramka wykonana po napisaniu modułu, nie przed UI_

## Moduł i UI

- [x] **T03.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`. — _dowód: src/Modules/WpfApp4.Modules.Cpm w App:Modules i WpfApp4.csproj; 16 testów w tests/Modules/WpfApp4.Modules.Cpm.Tests_
- [x] **T03.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała. — _dowód: CpmViewModel dziedziczy Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; ProgramController i ExpansionController (zgoda na zapis); bez joysticka i kartridża_
- [x] **T03.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`. — _dowód: tylko szablon w słowniku zasobów, bez code-behind; DynamicResource; klucze Cpm_* w obu resx; zrzut UI po polsku przejrzany_
- [x] **T03.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem. — _dowód: Konwencje CP/M 2.2 (wektory strony zerowej, FCB i command tail jak w CCP, user areas, kody BDOS); testy: słowo pod $0006, RET do $0000, ogon polecenia i FCB, ochrona zapisu, nazwy urządzeń Windows odrzucone_

## MCP aplikacji

- [x] **T03.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane. — _dowód: McpServerHostedService: cpm w opisach machineId, disk_insert przyjmuje folder, program_load pod 256, set_expansion drive-a-write_
- [x] **T03.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny. — _dowód: run_cpm.py przez MCP 21/21: boot Z80 i 8080, DIR, TYPE, .COM z folderu, ochrona zapisu, program_load, save/load state, debugger z breakpointem i pamięcią, DIAG8080, reset, disk_eject; zrzuty przejrzane. Funkcja BDOS 23 dodana później, pokryta tylko testami_
- [x] **T03.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej). — _dowód: smoke.py: 9/9 maszyn, 6/6 obrazów identycznych z T00-baseline_

## Zamknięcie

- [x] **T03.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie. — _dowód: emulation-checklist.ps1 new/set, validate OK (9 maszyn), wiersz CP/M w machines-roadmap.md, 3 pozycje TODO_
- [x] **T03.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie). — _dowód: import_verify zielone na stanie końcowym: build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie_
- [x] **T03.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`. — _dowód: gałąź import/T03-cpm: commity 53794e7, a2261e1 i commit CP/M; bez plików z roms/ poza manifest.json_

## Specyficzne

- [x] **T03.19** Nowy projekt CPU 8080 z testami zgodności. — _dowód: WpfApp4.Emu.Cpu.I8080; 39 testów i DIAG8080 zaliczony w teście i w działającej aplikacji_
- [x] **T03.20** CCP-lite i BDOS; niezaimplementowane funkcje BDOS wypisane jako braki. — _dowód: CCP-lite: DIR, TYPE, USER, HELP, uruchamianie .COM. BDOS 0-2, 6-32; atrapy: 3 (EOF), 4-5 (odrzucane). Brak: 33-37, 40 (komunikat i warm boot, test), CCP bez ERA/REN/SAVE_
- [x] **T03.21** Uruchamianie własnych plików `.COM`; brak bootu z obrazu dysku opisany jawnie. — _dowód: program_load i przycisk Uruchom .COM oraz nazwa po A>; brak bootu z obrazu dysku opisany w panelu, checkliście i roadmapie_
- [x] **T03.22** ZEXDOC na Z80 z wpfApp4 przechodzi. — _dowód: ZEXDOC na CpuZ80 z wpfApp4: wszystkie grupy OK, Tests complete, 46735197973 cykli w 6m38s (Release, WPFAPP4_ZEXDOC=1); domyślnie pomijany_
