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

- [x] **T07.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`. — _dowód: src/Modules/WpfApp4.Modules.Pet w App:Modules, WpfApp4.csproj, slnx i na pulpicie; 12 testów w tests/Modules/WpfApp4.Modules.Pet.Tests_
- [x] **T07.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała. — _dowód: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger i Expansion (disk-write); bez Joystick i Cartridge, bo PET ich nie ma (test i MCP odrzuca)_
- [x] **T07.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`. — _dowód: widok to wspólny RasterMachineView i CbmMediaCards, bez code-behind; napisy Nav_Pet i Pet_* w obu resx; zrzut strony sprawdzony po polsku_
- [x] **T07.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem. — _dowód: IEEE-488, tempo przerwania, czujniki magnetofonu na PA4/PA5, rejestr przesuwny VIA (karta 6522), CA2 i R9 w obrazie; każda osobliwość ma test, na prawdziwych ROM-ach_

## MCP aplikacji

- [x] **T07.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane. — _dowód: machineId pet w emulator_control i emulator_media; opisy machineId, send_text i set_expansion zaktualizowane_
- [x] **T07.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny. — _dowód: scenariusz MCP 43/43: 5 modeli, send_text, PNG, save/load, debugger, D64 (prawdziwa gra), D80 (syntetyczny), PRG, kaseta zapis/odczyt i nagłówek prawdziwej kasety, WAV_
- [x] **T07.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej). — _dowód: smoke.py: 13/13 maszyn startuje, raport bez błędów (zrzuty poza repo, bez porównania ze wzorcem T00)_

## Zamknięcie

- [x] **T07.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie. — _dowód: emulation-checklist new + statusy po testach (gamepad n/a), wiersz w machines-roadmap.md, superpet w futureMachinesFromWpfApp; validate OK 13 maszyn_
- [x] **T07.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie). — _dowód: import_verify: build 0 ostrzeżeń, testy, checklista i brak ROM-ów w gicie OK_
- [x] **T07.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`. — _dowód: gałąź import/T07-pet z commitami tylko tego zadania; roms/ ignorowane i nieobecne w gicie_

## Specyficzne

- [x] **T07.19** Pięć modeli jako profile, w tym 80 kolumn (CRTC) i pamięć 8096. — _dowód: profile pet-2001-8, pet-2001-32, pet-4032, pet-8032, pet-8096; 80 kolumn przez CRTC i bankowanie 8096 w testach; wszystkie startują w aplikacji_
- [x] **T07.20** Magistrala IEEE-488 i stacje; obrazy dyskietek przez UI i MCP. — _dowód: IEEE-488 ze stacją 8: D64 odczyt/zapis, D80 i PRG odczyt, przez UI i MCP; poprawione SAVE doklejające nazwę do pliku_
- [x] **T07.21** Klawiatury graficzna i biznesowa. — _dowód: klawiatura graficzna (2001, 4032) i biznesowa (8032, 8096) z tabel EDIT ROM; testy klawiszy z Shiftem na prawdziwych ROM-ach_
- [x] **T07.22** Odbiór wizualny i dźwiękowy na prawdziwych ROM-ach (w wpf-app niezamknięty). — _dowód: zrzuty 5 modeli, gry z D64 i strony 8032 obejrzane; ton CB2 zmierzony z WAV: 612,7 Hz przy oczekiwanych 612,7. Dźwięku nikt nie odsłuchał uchem_
