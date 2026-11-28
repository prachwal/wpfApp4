# T06 · Commodore Plus/4, C16, C116

- Poziom: średnie
- Zależy od: T05
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Plus4` (ok. 1700 linii, TED 7360 w środku). Testy: `Plus4*Tests.cs`.
ROM-y w `wpf-app/roms/plus4` (BASIC, KERNAL PAL i NTSC, 3+1).

## Rozpoznanie

- [ ] **T06.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy).
- [ ] **T06.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app.
- [ ] **T06.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada.

## Rdzeń

- [ ] **T06.04** Rdzeń Plus/4 przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`.
- [ ] **T06.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone.
- [ ] **T06.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem.
- [ ] **T06.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak.
- [ ] **T06.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI).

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
