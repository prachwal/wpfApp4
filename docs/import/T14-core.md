# T14 · IBM PC/AT 5170: rdzeń 80286 (etap 1)

Status: **rdzeń CPU 80286 przeniesiony, zbudowany i przetestowany** (tryb rzeczywisty i chroniony). Nie zrobiono
magistrali AT, maszyny, modułu, UI ani MCP (etapy 2+). Punkty w `docs/import/tasks/T14-pc-at.md` nie są odhaczone
(robi je użytkownik, `import_check`).

## 1. Rozpoznanie (T14.01–T14.03)

Źródło: `c:\Users\przem\source\wpf-app`, gałąź `codex/printers-implementation`, katalog
`src/Emulation/Cpu/WpfApp.Emu.Cpu/I80286` (śledzony w gicie: 14 plików `.cs` + csproj, 5088 linii).
Kopie w `.claude/worktrees/*` (np. `agent-a7f50f66197d95a90`) różnią się od gałęzi o 7 linii w `Cpu80286.cs`;
wybrano wersję z gałęzi głównej (identyczna z worktree `test-split`).

Zależności (co 286 bierze z istniejących typów, a czego nie powiela):

| Element | Gdzie | Uwagi |
|---|---|---|
| `IBus`, `IPortBus`, `Debugging`, `Snapshots` | `WpfApp4.Emu.Abstractions` | już są, bez zmian |
| `RmOperand` z 8086 (w `ICoprocessor8087`) | `WpfApp4.Emu.Cpu.I8086` | ponownie użyty |
| `ICoprocessor8087`, `ICoprocessorHost`, `Fpu80287`, `Fpu8087` | `WpfApp4.Emu.Cpu.I8086/Fpu` | już są (T10), bez zmian |
| `RmOperand` 286 (`Cpu80286SegmentRegister`) | `WpfApp4.Emu.Cpu.I80286` | własny typ oryginału (inny niż 8086), nie duplikat |

`import_drift` (`I8086`): 18 identycznych, 0 różnych, 0 tylko w wpfApp4. Nic współdzielonego nie zmieniono.

ROM-y: rdzeń CPU ich nie wymaga. Wektory SingleStepTests 80286 (MOO) nie są w repo ani lokalnie
(`wpf-app/conformance/vectors` ma 8086, 80386, 6502, Z80, nie 80286).

## 2. Co przeniesiono (T14.04, T14.06)

| Źródło (wpf-app) | Cel (wpfApp4) | Uwagi |
|---|---|---|
| `Cpu/I80286/*.cs` (Cpu80286 + partial: Advanced, Arithmetic, Control, Cycles, Descriptors, Flags, Opcodes, Operands, Shifts, Snapshot, StringOps; State, Support, RmOperand) | `src/Emulation/WpfApp4.Emu.Cpu.I80286/` | tylko zmiana przestrzeni nazw `WpfApp.*` → `WpfApp4.*` |
| `I80286/WpfApp.Emu.Cpu.I80286.csproj` | `WpfApp4.Emu.Cpu.I80286.csproj` | ref. do Abstractions i `WpfApp4.Emu.Cpu.I8086`; `InternalsVisibleTo` do testów |
| `Cpu80286Tests.cs` (82 testy) | `tests/Emulation/WpfApp4.Emu.Cpu.I80286.Tests/` | real/protected, deskryptory, wyjątki, przerwania, LOADALL |
| `Cpu80286LoadAllTests.cs` | j.w. | 1 test |
| `Fpu80287Tests.cs` | j.w. | 26 testów |
| `CpuDifferential8086Vs286Tests.cs` | j.w. | 5 testów; porównanie 8086 i 286 na tych samych danych |
| `Conformance.Tests/I80286/SingleStep80286Tests.cs` + `Moo286Reader.cs` | j.w. | wektory MOO przez zmienną `WPFAPP_SST286` (patrz §4) |
| `Cpu/QueueProbeTests.cs` | `tests/Emulation/WpfApp4.Emu.Cpu.I8086.Tests/QueueProbeTests.cs` | **odstępstwo**: test nie zależy od 286 (używa tylko `Cpu8086`), więc trafił do testów 8086; gated przez `WPFAPP_QPROBE` |
| — (nowe) | `Cpu80286PerformanceTests.cs` | benchmark wg wzorca 8086 (§5) |

Projekty dodane do `WpfApp4.slnx` (po jednej linii każdy); `Directory.Packages.props` bez zmian (wersje pakietów już tam są).

## 3. Testy (T14.06, T14.19, T14.23)

`dotnet build` obu projektów: 0 ostrzeżeń, 0 błędów. `dotnet test` (tylko dotknięte projekty):

| Projekt | Wynik |
|---|---|
| `WpfApp4.Emu.Cpu.I80286.Tests` | 114 zaliczonych, 1 pominięty, 0 niepowodzeń |
| — `Cpu80286Tests` | 82 / 82 |
| — `Fpu80287Tests` (T14.23) | 26 / 26 |
| — `Cpu80286LoadAllTests` (T14.23) | 1 / 1 |
| — `CpuDifferential8086Vs286Tests` (T14.23) | 5 / 5 (ok. 34 s) |
| — `Cpu80286PerformanceTests` | 1 / 1 |
| — `SingleStep80286Tests` | pominięty (brak wektorów, §4) |
| `WpfApp4.Emu.Cpu.I8086.Tests` | 145 zaliczonych, 5 pominiętych (wektory SingleStep 8086 i ten nowy `QueueProbe` bez zmiennej), 0 niepowodzeń |

Pełnego zestawu nie uruchamiano (zakaz w zadaniu). `WpfApp4.Emu.Cpu.I80286.Tests` nie ma jeszcze testów
PMODE na prawdziwym oprogramowaniu (patrz §6).

## 4. Pominięte testy i powody

- `SingleStep80286Tests`: pomijany bez `WPFAPP_SST286` (katalog z plikami `*.MOO.gz`, opcjonalnie `revocation_list.txt`
  w katalogu nadrzędnym). Wektory nie są w repo ani lokalnie. Skrypt `tools/fetch-conformance.ps1 -Only SingleStepTests-80286`
  istnieje w wpf-app; nie uruchamiano go (wymaga sieci i pobrania poza repo).
- `QueueProbeTests`: diagnostyka, pomija się bez `WPFAPP_QPROBE` (plik `.com`).
- Testy 8086 SingleStep: bez `WPFAPP_SST8086` (jak wcześniej, T10).

## 5. Wydajność (AGENTS.md)

Rdzeń nie został zmieniony względem wpf-app, więc nie ma pomiaru przed/po. Dodano benchmark
`Cpu80286PerformanceTests` (pętla INC/ADD/JMP w rzeczywistym trybie, 1 M kroków):

- 0 B alokacji w `Step()` po rozgrzewce (asercja w teście; wcześniej `Step_ShouldAllocateNothingAfterWarmup`).
- Przepustowość: ok. 5,2 M kroków/s (Debug, najlepszy z 3 przebiegów). Pomiar w Release nie wykonany.
- Marker `// perf-reviewed 2026-12-03` jest na klasie testu. Optymalizacji gorących ścieżek 286 nie robiono; to jest
  otwarte (patrz §6).

## 6. Odstępstwa i otwarte punkty (T14.22)

Z listy `docs/emulation/tasks/at286/` w wpf-app (stan z dokumentów, nie zweryfikowany tutaj):

| Punkt AT | Zakres | Stan w tym etapie |
|---|---|---|
| AT01 tablica cykli 286 (zero wait states), `ExactTiming` domyślnie wyłączone | CPU | **brak** (otwarte; cykle są w `Cpu80286.Cycles.cs`, bez tablicy weryfikowanej na sprzęcie) |
| AT02 `PMODE.EXE` z `tools/pctest` na maszynie 5170 (wejście w PM, zapis > 1 MB, naruszenia limitu) | CPU/magistrala | **brak** (wymaga gotowego EXE i ROM-u AT; magistrala w etapie 2) |
| AT03 PMODE2 (bramki, zadania) | CPU | **zablokowane** w wpf-app; nie przenoszono |
| AT09 boot FreeDOS z obrazu 1,2 MB | FDC/HD | etap magistrali (poza T14 etap 1) |
| AT11 wybór BIOS-u AT o otwartej licencji, rejestracja 80286 w fabryce CPU, POST do FreeDOS, INT 15h 87h/88h/89h | BIOS/maszyna | **brak** (etap 2+) |
| AT12 EGA 5154 UI, start przez MCP | UI | **brak** (etap 3+) |
| AT13 `PMODE.EXE`, `A20TEST.EXE`, `CMOSDUMP.EXE`, `KBCTEST.EXE`, XMS (HIMEM), dema, perf `pc-at-idle` | programy | **brak** |
| AT14 przegląd z IBM 5170 TRM, pełny przebieg, lista luk (LOADALL, nieudokumentowane zachowania 286) | zamknięcie | **brak** |

Dodatkowo, w samym kodzie 286:
- Wyjątki wykrywane w `SingleStep80286Tests` (`KnownCaptureAnomalies`, 4 wektory IDIV r/m8 z Harris 80C286) są przeniesione
  razem z testem. Przy pierwszym uruchomieniu na wektorach trzeba je potwierdzić.
- Brak weryfikacji na prawdziwym oprogramowaniu 286 (PMODE, DOS w trybie chronionym); tylko testy jednostkowe i porównanie z 8086.

Następne kroki (etap 2, nie zrobione): magistrala AT (`AtBus`), 8042, CMOS, WD1003, profil `ibm-pc-5170`, BIOS
z licencją, moduł UI i MCP, dokumentacja `machines-roadmap.md` i checklista (T14.16).

## 7. Lista ROM-ów (T14.03)

Pliki tylko lokalnie w `roms/` (ignorowane przez Git, nie redystrybuowane). Wartości z `zlib.crc32`, sprawdzone 2026-12-03.

| Plik | Rozmiar | CRC32 | Uwagi |
|---|---|---|---|
| `ibm-pc-at-5170/ibm-pc-at-5170-bios.rom` | 65536 B | 92AB64AC | BIOS AT z datą 01/10/84; nie czyta typu dysku 47 z CMOS. Prawa: ROM własny użytkownika, tylko do lokalnych testów. |
| `ibm-ega/ibm-ega-option.rom` | 16384 B | 2F2FBC40 | Option ROM EGA; bez niego BIOS AT zgłasza 162/401. |
| `ibm-vga/vgabios-lgpl-8086.bin` | 32768 B | FDED1D0B | Bochs LGPL VGABios 0.8a (LGPL-2.1), zbudowany lokalnie dla 8086/286. |
| `ibm-vga/VGA9.F16` | 4096 B | 3C0AA3EE | Font VGA 9x16, opcjonalny (jest font wbudowany). |

Obrazy dysków (`images/`) też są tylko lokalne i ignorowane przez Git.
