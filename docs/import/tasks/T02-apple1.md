# T02 · Apple I

- Poziom: łatwe
- Zależy od: T01
- Blokada: brak

Źródło: `src/Emulation/Devices/WpfApp.Emu.Devices/Apple1` i `Pia6820` (ok. 600 linii). Testy: `Apple1Tests.cs`, `Apple1WozTests.cs`, `Apple1DisplayTests.cs`.
ROM-y w `wpf-app/roms/apple1`: `apple1-woz.rom`, `apple1-integer-basic.rom`, `apple1-minimonitor.rom`. wpfApp4 ma już font `apple1-2513.bin`.
Uwaga: moduł Atari ma własną klasę PIA; przed przeniesieniem `Pia6820` sprawdzić kolizję.

## Rozpoznanie

- [x] **T02.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: Przeczytane Apple1/*, Pia6820, Apple1Roms, PastePacer, FontSource, machine.json i testy; PIA, CassetteDeck, MemoryMapBuilder, Cpu6502, Disassembler6502 i dekoder 2513 to istniejące typy wpfApp4_
- [x] **T02.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: import_drift: Devices.C64 różni się w 5 plikach (m.in. TzxPulses), Cpu.Mos6502 w 2; zostają wersje wpfApp4, nic nie nadpisane_
- [x] **T02.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. — _dowód: roms/apple1 lokalnie, ignorowane: woz 256 B CRC A30B6AF5, integer-basic 4096 B 52A2859F, 2513 1024 B D4CA329D, minimonitor 256 B B0DC6934 (identyczny z generowanym w kodzie); brak apple1-aci.rom (256 B) i krusader: PROM ACI opcjonalny, test z nim pomijany; redystrybucji nie robimy_

## Rdzeń

- [x] **T02.04** Rdzeń Apple I przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: src/Emulation/WpfApp4.Emu.Machines.Apple1 dodany do WpfApp4.slnx, bez nowych pakietów_
- [x] **T02.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: commit 1a334da: PIA do Devices.C64, Apple1CharacterRom do Abstractions, Machine.RunInstruction; pełny dotnet test zielony, 0 ostrzeżeń_
- [x] **T02.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: Apple1MachineTests.cs; pominięte: Krusader i testy hosta AddEmulation (brak ROM-u i takiego hosta), Apple1PastePacer i PcTerminal.Paste (zastępuje je kolejka wejścia), Pia6820Tests (układ już był w wpfApp4, testy wymagają FluentAssertions)_
- [x] **T02.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. — _dowód: Apple1RealRomTests: Woz dump pamięci i listing w Integer BASIC wypisuje 42; test ACI pomijany bez PROM-u_
- [x] **T02.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone po przeniesieniu rdzenia_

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
