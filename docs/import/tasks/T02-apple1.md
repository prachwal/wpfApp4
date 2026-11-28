# T02 · Apple I

- Poziom: łatwe
- Zależy od: T01
- Blokada: brak

Źródło: `src/Emulation/Devices/WpfApp.Emu.Devices/Apple1` i `Pia6820` (ok. 600 linii). Testy: `Apple1Tests.cs`, `Apple1WozTests.cs`, `Apple1DisplayTests.cs`.
ROM-y w `wpf-app/roms/apple1`: `apple1-woz.rom`, `apple1-integer-basic.rom`, `apple1-minimonitor.rom`. wpfApp4 ma już font `apple1-2513.bin`.
Uwaga: moduł Atari ma własną klasę PIA; przed przeniesieniem `Pia6820` sprawdzić kolizję.

## Rozpoznanie

- [ ] **T02.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy).
- [ ] **T02.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app.
- [ ] **T02.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada.

## Rdzeń

- [ ] **T02.04** Rdzeń Apple I przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`.
- [ ] **T02.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone.
- [ ] **T02.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem.
- [ ] **T02.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak.
- [ ] **T02.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI).

## Moduł i UI

- [ ] **T02.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`.
- [ ] **T02.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała.
- [ ] **T02.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`.
- [ ] **T02.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem.

## MCP aplikacji

- [ ] **T02.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane.
- [ ] **T02.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny.
- [ ] **T02.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej).

## Zamknięcie

- [ ] **T02.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie.
- [ ] **T02.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie).
- [ ] **T02.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`.

## Specyficzne

- [ ] **T02.19** Ekran 40x24 z fontem 2513 i migającym kursorem.
- [ ] **T02.20** Kaseta ACI (WAV) przez UI i `emulator_media`.
- [ ] **T02.21** Wklejanie listingu; wybór ROM-u monitora i Integer BASIC.
