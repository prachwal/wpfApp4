# T11 · IBM PC 5150 i XT 5160: rdzeń

- Poziom: bardzo trudne
- Zależy od: T10
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Pc` (część XT) i `Devices/Pc`. Testy: `AllPcProfilesBootTests.cs`, `PcBiosTests.cs`.
BIOS domyślny GLaBIOS (GPLv3): przed dołączeniem czegokolwiek sprawdzić licencję. Obrazy w `wpf-app/roms/ibm-pc-5150`.

## Rozpoznanie

- [ ] **T11.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy).
- [ ] **T11.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app.
- [ ] **T11.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada.

## Rdzeń

- [ ] **T11.04** Rdzeń PC XT przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`.
- [ ] **T11.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone.
- [ ] **T11.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem.
- [ ] **T11.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak.
- [ ] **T11.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI).

## Moduł i UI

- [ ] **T11.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`.
- [ ] **T11.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała.
- [ ] **T11.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`.
- [ ] **T11.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem.

## MCP aplikacji

- [ ] **T11.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane.
- [ ] **T11.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny.
- [ ] **T11.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej).

## Zamknięcie

- [ ] **T11.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie.
- [ ] **T11.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie).
- [ ] **T11.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`.

## Specyficzne

- [ ] **T11.19** PIC 8259, PIT 8253, PPI 8255, DMA 8237 z testami.
- [ ] **T11.20** CGA i MDA.
- [ ] **T11.21** Dyskietki 360K, 720K i 1.44M; zapisy zostają w pamięci do zapisania.
- [ ] **T11.22** Klawiatura XT; boot DOS z lokalnego obrazu.
