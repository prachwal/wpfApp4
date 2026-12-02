# T14 · IBM PC/AT 5170 (80286)

- Poziom: bardzo trudne
- Zależy od: T12
- Blokada: brak

Źródło: `Cpu/I80286` (ok. 5200 linii), `AtBus.cs`, `PcAtMachine.cs`, `VgaAdapter.cs`. Testy: `PcAtMachineTests.cs`, `VgaAdapterTests.cs`.
Według dokumentacji wpf-app plan AT02-AT13 jest otwarty. BIOS w `wpf-app/roms/ibm-pc-at-5170`.

## Rozpoznanie

- [ ] **T14.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy).
- [ ] **T14.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app.
- [ ] **T14.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada.

## Rdzeń

- [ ] **T14.04** Rdzeń PC/AT przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`.
- [ ] **T14.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone.
- [ ] **T14.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem.
- [ ] **T14.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak.
- [ ] **T14.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI).

## Moduł i UI

- [ ] **T14.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`.
- [ ] **T14.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała.
- [ ] **T14.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`.
- [ ] **T14.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem.

## MCP aplikacji

- [ ] **T14.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane.
- [ ] **T14.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny.
- [ ] **T14.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej).

## Zamknięcie

- [ ] **T14.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie.
- [ ] **T14.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie).
- [ ] **T14.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`.

## Specyficzne

- [ ] **T14.19** 80286 z trybem chronionym i testami zgodności.
- [ ] **T14.20** Magistrala AT, kontroler 8042, CMOS RTC, WD1003.
- [ ] **T14.21** VGA z VGABIOS (licencja sprawdzona).
- [ ] **T14.22** Otwarte punkty AT z wpf-app przejrzane i spisane jako braki.

## Dodane w trakcie

- [ ] **T14.23** Dokończyć testy z T10, które zależą od 286: Fpu80287Tests, Cpu80286LoadAllTests, QueueProbeTests, CpuDifferential8086Vs286Tests.
