# T03 · CP/M 8080 i Z80

- Poziom: łatwe
- Zależy od: T01
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Cpm` i `Programs` (ok. 960 linii), procesor `Cpu/I8080` (ok. 310 linii). Testy: `CpmMachineTests.cs`, `CpmBdosTests.cs`, `CpmMachineConformanceTests.cs`.
Z80 w wpfApp4 różni się od wpf-app w 11 plikach (m.in. hak fetch dla ZX): używamy wersji wpfApp4.

## Rozpoznanie

- [ ] **T03.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy).
- [ ] **T03.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app.
- [ ] **T03.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada.

## Rdzeń

- [ ] **T03.04** Rdzeń CP/M przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`.
- [ ] **T03.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone.
- [ ] **T03.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem.
- [ ] **T03.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak.
- [ ] **T03.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI).

## Moduł i UI

- [ ] **T03.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`.
- [ ] **T03.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała.
- [ ] **T03.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`.
- [ ] **T03.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem.

## MCP aplikacji

- [ ] **T03.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane.
- [ ] **T03.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny.
- [ ] **T03.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej).

## Zamknięcie

- [ ] **T03.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie.
- [ ] **T03.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie).
- [ ] **T03.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`.

## Specyficzne

- [ ] **T03.19** Nowy projekt CPU 8080 z testami zgodności.
- [ ] **T03.20** CCP-lite i BDOS; niezaimplementowane funkcje BDOS wypisane jako braki.
- [ ] **T03.21** Uruchamianie własnych plików `.COM`; brak bootu z obrazu dysku opisany jawnie.
- [ ] **T03.22** ZEXDOC na Z80 z wpfApp4 przechodzi.
