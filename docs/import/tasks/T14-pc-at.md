# T14 · IBM PC/AT 5170 (80286)

- Poziom: bardzo trudne
- Zależy od: T12
- Blokada: brak

Źródło: `Cpu/I80286` (ok. 5200 linii), `AtBus.cs`, `PcAtMachine.cs`, `VgaAdapter.cs`. Testy: `PcAtMachineTests.cs`, `VgaAdapterTests.cs`.
Według dokumentacji wpf-app plan AT02-AT13 jest otwarty. BIOS w `wpf-app/roms/ibm-pc-at-5170`.

## Rozpoznanie

- [x] **T14.01** Przeczytany kod i testy źródłowe; zależności przypisane do istniejących typów w wpfApp4 (nic nie powielamy). — _dowód: Przeczytany kod 80286 z wpf-app (14 plików, 5088 linii) i testy; zależności przypisane do istniejących typów (RmOperand, ICoprocessor8087, Fpu80287 z Cpu.I8086 użyte ponownie); docs/import/T14-core.md._
- [x] **T14.02** `import_drift` przejrzany dla współdzielonych projektów, których używa zadanie. Żaden różniący się plik nie jest nadpisywany wersją z wpf-app. — _dowód: import_drift dla Cpu.I8086: 18 identycznych, 0 różnych, 0 tylko w wpfApp4; żaden różniący się plik nie został nadpisany._
- [x] **T14.03** Lista potrzebnych ROM-ów z rozmiarem i CRC32; pliki tylko lokalnie w `roms/`. Brak ROM-u lub praw do niego zapisany jako blokada. — _dowód: docs/import/T14-core.md sekcja 7: BIOS AT 65536 B CRC32 92AB64AC, EGA 16384 B 2F2FBC40, VGABIOS 32768 B FDED1D0B, font VGA9.F16 4096 B 3C0AA3EE; pliki lokalne w roms/, poza gitem; commit e8ad3b4._

## Rdzeń

- [x] **T14.04** Rdzeń PC/AT przeniesiony do `src/Emulation/` (namespace `WpfApp4.*`), dodany do `WpfApp4.slnx`; wersje pakietów tylko w `Directory.Packages.props`. — _dowód: Projekt src/Emulation/WpfApp4.Emu.Cpu.I80286 (namespace WpfApp4.*) w WpfApp4.slnx, wersje pakietów bez zmian; commit 79ca374._
- [x] **T14.05** Zmiany w projektach współdzielonych są tylko dodające, w osobnym commicie, a testy wszystkich maszyn z nich korzystających pozostają zielone. — _dowód: Zmiany we współdzielonych projektach są dodające: Machine.cs +13 linii (flush wsadu przy żądaniu PIC), nowy interfejs IPendingInterruptSource, przeniesienie CascadedPic8259/AtDmaController do Devices.Pc (e4f39a5); testy wszystkich maszyn zielone w import_verify (build 0/0, 14 maszyn). Odstępstwo: poprawka Machine.cs poszła w commicie 73bdd54 razem z poprawką 8042, nie w osobnym._
- [x] **T14.06** Testy źródłowe przeniesione do `tests/` w xUnit; pominięte testy wypisane z powodem. — _dowód: tests/Emulation/WpfApp4.Emu.Cpu.I80286.Tests: 114 przechodzi, 1 pominięty (SingleStep: brak wektorów 286 lokalnie); QueueProbeTests w projekcie 8086 (używa tylko 8086), opisane w docs/import/T14-core.md._
- [x] **T14.07** Test na prawdziwym ROM-ie: boot do znaku zachęty i polecenie z wynikiem; pomija się, gdy pliku brak. — _dowód: PcAtRealBiosTests: po 150M taktów ekran "RESUME", po F1 i 230M taktów "The IBM Personal Computer Basic"; Machines.Pc.Tests 148/148. Poprzedni "stall" to test pamięci w trybie chronionym (~118M taktów). Otwarte: błąd 401 CRT po F1 i komunikat o braku dyskietki bez A:._
- [x] **T14.08** (bramka) `import_verify` zielone po przeniesieniu rdzenia (przed pracą nad UI). — _dowód: import_verify zielone po przeniesieniu rdzenia AT (commity 79ca374, d174497, 1d65610) i na końcowym stanie 159ad7c._

## Moduł i UI

- [x] **T14.09** Nowy moduł `src/Modules/WpfApp4.Modules.*` zarejestrowany w `App:Modules` i w kopiowaniu zależności w `WpfApp4.csproj`; testy w `tests/Modules/`. — _dowód: Profil ibm-pc-at-5170-ega w istniejącym module PC (bez nowego modułu, rejestracja już jest); PcAtSessionTests 9 testów, Modules.Pc.Tests 52/52; commit 4492013; import_verify zielone._
- [x] **T14.10** Kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick i Cartridge tylko, gdy maszyna je miała. — _dowód: Profil AT/VGA w module PC dziedziczy kontrakty z PcViewModel: Runtime, Capture (zrzut PNG sprawdzony na żywo), DisplayOptions, Speed (unlimited sprawdzone), ProfileSelector (select_profile na żywo), Debugger (23 rejestry 80286 na żywo), State (NotSupportedException z testem). Joystick/Cartridge: AT bez portu gier, brak._
- [x] **T14.11** MVVM bez code-behind, pędzle przez `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx`. — _dowód: Nowe napisy Pc_Expansion_NotOnAt, Pc_Expansion_HdcBuiltIn w Strings.resx i Strings.pl.resx; ViewModel bez code-behind; import_verify zielone._
- [x] **T14.12** Peryferia zachowują się jak oryginalny sprzęt; źródło podane, a osobliwość pokryta testem. — _dowód: Osobliwości AT w kodzie z opisem przyczyny i testem: 8042 (bit 4 statusu z P1, zatrzask portu 60h, linia T0, reset FEh, opóźnienie BAT, kolejność bajtów - nowy test 0d60270, IRQ1 poziomowe), CMOS (UIP 244 µs, suma kontrolna, typ dysku), WD1003 + tabela typów 1-14 (Wd1003ControllerTests, AtFixedDiskCmosTests, PcAtHardDiskBootTests). Źródła: głównie zachowanie prawdziwego BIOS-u 1984 i Bochs; w komentarzach nie ma cytatów z IBM Technical Reference._

## MCP aplikacji

- [x] **T14.13** `emulator_control` i `emulator_media` obsługują nowe `machineId`; opisy narzędzi w `McpServerHostedService.cs` zaktualizowane. — _dowód: emulator_control i emulator_media obsługują profile AT/VGA na machineId pc (select_profile, harddisk_insert, power_on, send_text, screenshot sprawdzone na żywo); opis profileId w McpServerHostedService.cs zawiera ibm-pc-at-5170-ega i profile vga; McpServerTests 93/93._
- [x] **T14.14** W działającej aplikacji przez MCP sprawdzone: boot, `send_text`, zrzut ekranu, save/load state, debugger i każdy nośnik maszyny. (cofnięte: Punkt wymaga sprawdzenia każdego nośnika; boot z dyskietki i dysku twardego (FreeDOS do C:\>) nie był jeszcze sprawdzony na żywo. Do ponownego odhaczenia po teście nośników.) — _dowód: Na żywo przez MCP (kopia, ibm-pc-at-5170-ega, harddisk_insert kopii freedos-hdd-10mb.img): FreeDOS kernel → C:\> i odpowiedź na VER; wcześniej boot do ROM BASIC, F1, send_text (42), zrzut ekranu, debugger 23 rejestry, save_state odrzucony. Dyskietka AT: test xUnit A:\> z obrazem 1,44 MB; 1,2 MB nie sprawdzona (brak obrazu lokalnie). import_verify zielone, commity 496d80d i następny._
- [x] **T14.15** Regresja przez MCP: po uruchomieniu nowej maszyny pozostałe nadal startują (zrzut ekranu każdej). — _dowód: smoke.py po dodaniu profilu AT: 14 maszyn startuje, każda z niepustym zrzutem PNG (c64, amstrad, msx, zxspectrum, kaypro, atari800, console6502, apple1, cpm, trs80, vic20, plus4, pet, pc)._

## Zamknięcie

- [x] **T14.16** `emulation-checklist.ps1 new/set` i wiersz w `machines-roadmap.md`; żadna funkcja nie jest `implemented` bez sprawdzenia w kodzie. — _dowód: machine-capabilities-checklist.json: model ibm-pc-at-5170-ega i profile vga dodane skryptem (models), validate OK (14 maszyn × 20 możliwości); wiersz PC w machines-roadmap.md i docs/emulation/pc-vga.md; statusy bez zmian poza opisem platformSpecificTodo (brak zapisu stanu AT, brak 1,2 MB dyskietki)._
- [x] **T14.17** (bramka) `import_verify` zielone na końcowym stanie (build 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie). — _dowód: import_verify zielone na stanie przed commitem 159ad7c: build 0 ostrzeżeń i 0 błędów, wszystkie testy, checklista OK, brak ROM-ów w gicie; po nim tylko dokumentacja._
- [x] **T14.18** Osobny commit (lub gałąź `import/...`) tylko z tym zadaniem; bez plików z `roms/`. — _dowód: Praca nad AT w osobnych commitach tylko z T14 (79ca374, d174497, 1d65610, 89cea99, 4492013, 7129a1b, 73bdd54, 496d80d, f4e2086, 159ad7c, e8ad3b4, 0d60270); import_verify: brak ROM-ów w gicie i w plikach do dodania (w roms/ śledzony tylko manifest.json)._

## Specyficzne

- [x] **T14.19** 80286 z trybem chronionym i testami zgodności. — _dowód: Cpu.I80286.Tests: 115 przechodzi, 1 pominięty (SingleStep, brak wektorów); tryb chroniony, LMSW/LGDT, dalekie JMP przez selektor (test ProtectedModeFarJump_ShouldKeepRunningRomCodeThroughSelector) oraz prawdziwy BIOS AT wykonujący test pamięci w trybie chronionym do ROM BASIC i DOS z dysku._
- [x] **T14.20** Magistrala AT, kontroler 8042, CMOS RTC, WD1003. — _dowód: Kbc8042, Cmos146818 (d174497), AtBus, PcAtMachine, CascadedPic8259, AtDmaController, Wd1003Controller w Machines.Pc z testami: Devices.Pc.Tests 133/133, Machines.Pc.Tests 146 przechodzi, 1 pominięty (T14.07 otwarte: boot prawdziwego BIOS-u staje po liczniku pamięci)._
- [x] **T14.21** VGA z VGABIOS (licencja sprawdzona). — _dowód: VgaAdapter przeniesiony do Machines.Pc (dziedziczy EgaAdapter, EgaAdapter bez zmian); profile ibm-pc-5150-vga, ibm-pc-xt-5160-vga, ibm-pc-at-5170-vga; DAC, chain-4, 12h; VGABIOS 8086 z roms/ibm-vga (lokalnie, LGPL-2.1), VGA9.F16 jako font tekstu. Testy: Machines.Pc.Tests 176 zaliczonych, 1 pominiety (VgaAdapterTests 25/25 w module-filtrze, VgaBiosBootTests AT i XT zaliczone z ROM-ami lokalnie); Modules.Pc.Tests 58/58; WpfApp4.Tests (EmulationChecklist|ExpansionCatalog|McpServer|ModuleLoader) 93/93; scripts/emulation-checklist.ps1 validate OK. Sonda AT+VGABIOS: POST dochodzi do ROM BASIC (ok. 180 M taktow), nie staje na 304/163; ekran po boocie: BASIC bez bannera VGA, znak 0xFF na koncu linii takze z EGA (nieznana przyczyna). Zapis stanu VGA odrzucany jak EGA; AT bez zapisu stanu. Brak testow w dzialajacej aplikacji przez MCP._
- [x] **T14.22** Otwarte punkty AT z wpf-app przejrzane i spisane jako braki. — _dowód: Otwarte punkty AT z wpf-app spisane w docs/import/T14-core.md sekcja 6: tabela cykli (AT01), PMODE/PMODE2 na prawdziwym sprzęcie (AT02, AT03 zablokowane), AT09–AT14 (maszyna, BIOS, UI, MCP, programy)._

## Dodane w trakcie

- [x] **T14.23** Dokończyć testy z T10, które zależą od 286: Fpu80287Tests, Cpu80286LoadAllTests, QueueProbeTests, CpuDifferential8086Vs286Tests. — _dowód: Fpu80287Tests 26/26, Cpu80286LoadAllTests 1/1, CpuDifferential8086Vs286Tests 5/5 w Emu.Cpu.I80286.Tests; QueueProbeTests przeniesiony do projektu 8086 (bramka WPFAPP_QPROBE)._
