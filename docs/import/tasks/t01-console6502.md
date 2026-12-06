# T01 · Konsola 6502

- Poziom: bardzo łatwe
- Zależy od: T00
- Blokada: brak

Źródło: `src/Emulation/Machines/WpfApp.Emu.Machines/Console6502` (ok. 100 linii). Testy: `Console6502Tests.cs`. Bez nowych urządzeń.
Pierwszy import: ma sprawdzić wzorzec modułu na najmniejszym przykładzie.

## Rozpoznanie

- [x] **T01.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: Przeczytane Console6502ProgramLoader, ConsoleRoms, profil console6502 i Console6502Tests. Wykorzystane istniejące: Emu.Runtime, Cpu.Mos6502, ConsolePort z Devices.C64._
- [x] **T01.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: Runtime identyczny; Mos6502 różni się 2 plikami i zostaje wersja wpfApp4; ConsolePort nie należy do różniących się plików. Niczego nie skopiowano z wpf-app do projektów współdzielonych._
- [x] **T01.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. — _dowód: Brak zewnętrznych ROM-ów: firmware (8 KiB) generuje kod, jak w ConsoleRoms z wpf-app._

## Rdzeń

- [x] **T01.04** Rdzeń konsoli 6502 przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: src/Emulation/WpfApp4.Emu.Machines.Console6502 (bez nowych pakietów), wpisy w WpfApp4.slnx. Maszyna budowana w kodzie zamiast z profilu JSON, jak inne maszyny wpfApp4._
- [x] **T01.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: Żaden istniejący projekt współdzielony nie został zmieniony._
- [x] **T01.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: tests/Emulation/...Console6502.Tests: 10/10 (najpierw RED: brak typu). Przeniesione testy banera, echa, CR, determinizmu, ładowania i granic RAM, dodane przypadki graniczne i pusty program. Pominięty test połączenia z hostem (brak tej warstwy w wpfApp4)._
- [x] **T01.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. — _dowód: Maszyna nie ma zewnętrznego ROM-u; na generowanym firmware: baner READY, echo wejścia i uruchomienie programu .bin z wynikiem na konsoli (testy zawsze wykonywane)._
- [x] **T01.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone po przeniesieniu rdzenia: build 0 ostrzeżeń, testy, checklista, strażnik ROM/fontów._

## Moduł i UI

- [x] **T01.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`. — _dowód: WpfApp4.Modules.Console6502: App:Modules, ProjectReference, _AppModuleProject i kopie zależności (build i publish), pulpit; testy w tests/Modules (16/16)._
- [x] **T01.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała. — _dowód: Runtime, Capture (WAV zwraca false: brak dźwięku), DisplayOptions, Speed, ProfileSelector, State, Debugger i nowy ProgramController; bez Joystick i Cartridge._
- [x] **T01.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`. — _dowód: Code-behind tylko InitializeComponent; napisy w Strings.resx i Strings.pl.resx (w tym filtr .bin). Etykiety techniczne debuggera (BP $, RAM $, PNG) bez tłumaczenia; kolory obudowy ekranu jak w pozostałych widokach._
- [x] **T01.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem. — _dowód: Peryferium to port konsoli z wpf-app ($D000 dane, $D001 status). Osobliwość: odczyt danych zjada znak; debugger go nie czyta (testy DebuggerPeekDoesNotConsumeConsoleInput i DebuggerStops...)._

## MCP aplikacji

- [x] **T01.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane. — _dowód: machineId console6502 w opisach obu narzędzi; nowa akcja emulator_media program_load z loadAddress i startAddress._
- [x] **T01.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny. — _dowód: Skrypt MCP na działającej aplikacji, 10/10: boot, send_text, save/load, program_load (też odrzucenie poza RAM), debugger, pamięć, breakpoint, reset; zrzut interfejsu obejrzany._
- [x] **T01.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej). — _dowód: smoke.py 7/7 (katalog T01-console6502 w %LOCALAPPDATA%); 5 rozmiarów PNG jak we wzorcu T00, C64 różni się fazą kursora (obejrzany)._

## Zamknięcie

- [x] **T01.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie. — _dowód: emulation-checklist.ps1 new/set/validate (7 maszyn OK) i wiersz w machines-roadmap.md; telemetria oznaczona partial._
- [x] **T01.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie). — _dowód: import_verify zielone na końcowym stanie: build 0 ostrzeżeń, testy, checklista, strażnik ROM/fontów._
- [x] **T01.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`. — _dowód: Gałąź import/T01-console6502 z osobnymi commitami zadania; w indeksie brak plików z roms/, ROM-ów, fontów i zrzutów._

## Specyficzne

- [x] **T01.19** Wczytywanie programu `.bin` z UI i z MCP. — _dowód: Z UI: przycisk Wczytaj .bin z adresami; z MCP: emulator_media program_load, sprawdzone na działającej aplikacji._
- [x] **T01.20** Wzorzec nowej maszyny poprawiony o to, co wyszło w praktyce. — _dowód: new-machine-pattern.md uzupełniony: dispatcher aplikacji, plastry cyklowe 6502, odczyty z efektami ubocznymi, licznik modułów w teście DI, kontrakt i akcja MCP._
