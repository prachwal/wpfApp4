# Plan: moment próbkowania IRQ i NMI w rdzeniu 6502/6510

## Cel i zakres

Naprawa momentu, w którym rdzeń `StateMachineCpuCore` (CPU MOS 6502/6510) uznaje linię IRQ lub NMI za aktywną, tak aby pięć programów z pakietu Wolfganga Lorenza, które dziś zawodzą na C64, przechodziło: `cia2ta`, `cia2tb`, `nmi`, `imr`, `irq`.

Obejmuje rdzeń [StateMachineCpuCore](../../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/CycleExact/StateMachineCpuCore.cs), jego połączenie z C64 ([C64CycleMachine](../../../src/Emulation/WpfApp4.Emu.Machines.C64/C64/Cycle/C64CycleMachine.cs), [C64CiaPair](../../../src/Emulation/WpfApp4.Emu.Devices.C64/Chips/Cia/C64CiaPair.cs)) oraz programy testowe.

Poza zakresem: układ CIA (jego potok timera przechodził 12 z 17 programów Lorenza, zob. [machines-roadmap.md](../machines-roadmap.md); jedyna zmiana w CIA w etapie 2 to zatrzask przerwania), CPU 65C02 poza skutkami wspólnego rdzenia, CPU 68000 i x86.

## Stan

w toku. Aktualizacja: 2026-12-10. Etapy 0, 1 i 2 wykonane (niezatwierdzone w git), etapy 3–5 niewykonane. Wynik Lorenza po etapie 2: 17 z 17 (po etapie 1 było 14).

## Diagnoza

Pewne (sprawdzone testem `InterruptPollingTests` na obecnym rdzeniu):

- NMOS 6502 odpytuje linie przerwań na końcu przedostatniego cyklu każdej instrukcji (NESdev, „CPU interrupts"; MOS Hardware Manual §3.4). Linia, która staje się aktywna w ostatnim cyklu instrukcji, jest obsługiwana dopiero po następnej instrukcji.
- Rdzeń odpytuje w `Fetch()` ([StateMachineCpuCore.Phases.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/CycleExact/StateMachineCpuCore.Phases.cs)), czyli na końcu ostatniego cyklu. Przerwanie wchodzi więc o jedną instrukcję za wcześnie, gdy linia zmienia się w ostatnim cyklu. Dotyczy to IRQ i NMI jednakowo, dla instrukcji o długości 2–7 cykli (14 z 15 przypadków testowych czerwonych, jedyny zielony to linia aktywna od początku).
- To zgadza się z objawami: `imr` zgłasza „IRQ IN CLOCK 2" (IRQ przyjęty za wcześnie), a roadmapa już wcześniej opisuje NMI jako „brane zbyt wcześnie".

Hipoteza „jedna naprawa załatwia wszystkie pięć programów" potwierdziła się częściowo: po etapie 1 przechodzą `cia2ta` i `cia2tb`, zawodzą `nmi`, `imr` i `irq`. Dla tych trzech trzeba będzie jeszcze dostroić opóźnienie linii NMI/IRQ między CIA a CPU (etap 2) i że część kompensacji siedzi dziś w układach (dwustopniowa widoczność IRQ starego 6526, `Revision` w [Cia6526.cs](../../../src/Emulation/WpfApp4.Emu.Devices.C64/Chips/Cia/Cia6526.cs)). Nie wiadomo też, czy `irq` zawodzi z tego samego powodu: jego ekran nie był analizowany.

Rozstrzygnięcie po etapie 2: przyczyny `nmi`, `imr` i `irq` siedziały w CPU i w zatrzasku przerwania CIA, a nie w opóźnieniu linii między układem a CPU (zob. etap 2).

Konwencja czasu użyta w testach: wywołanie `SetIrq(true)` / `RaiseNmi()` przed `Tick` numer `k` znaczy „linia jest aktywna, gdy kończy się cykl `k`". Tak działa urządzenie, które zmienia linię w swoim takcie po cyklu CPU `k-1` (kolejność w C64: `raster.Tick()` z cyklem CPU, potem `cias.Tick()`).

## Etapy

### Etap 0: programy testowe i diagnoza (wykonany)

- [x] [InterruptPollingTests.cs](../../../tests/Emulation/WpfApp4.Emu.Cpu.Mos6502.Tests/InterruptPollingTests.cs): 15 przypadków bez ROM-ów, instrukcje 2–7 cykli, IRQ i NMI aktywne w każdym cyklu; kontrola, że linia aktywna od początku jest obsłużona przed pierwszą instrukcją. Wynik przed naprawą: 14 czerwonych, 1 zielony.
- [x] Pozostałe testy przerwań rdzenia (CLI/SEI/PLP/RTI, rozgałęzienia, przejęcie wektora, utrata NMI w 5. cyklu) są w [CycleSteppedTests.cs](../../../tests/Emulation/WpfApp4.Emu.Cpu.Mos6502.Tests/CycleSteppedTests.cs) i przechodzą; muszą dalej przechodzić.
- [x] Pakiet Lorenza przez `C64CiaReferenceSuiteTests` (zmienna `CIA_REF_DIR`; od etapu 2 uruchamia wszystkie 17 programów).

### Etap 1: próbkowanie na przedostatnim cyklu w rdzeniu (wykonany)

Cel: wszystkie przypadki `InterruptPollingTests` zielone, a istniejące testy rdzenia bez zmian.

- [x] W `Tick()` zapamiętywać poziom IRQ i zatrzask NMI w rejestrze opóźnionym o jeden cykl, a w `Fetch()` używać wartości z przedostatniego cyklu poprzedniej instrukcji. Bez alokacji, bez gałęzi poza dwiema kopiami `bool` na cykl.
- [x] Przejrzeć miejsca, które dziś czytają `IrqLevel` w środku instrukcji i muszą dostać tę samą wartość: `_deferIrq` i `_irqAccepted` w `StateMachineCpuCore.Operations.cs` (CLI/SEI), `Phases.Stack.cs` (PLP/RTI), `Phases.Branches.cs` (rozgałęzienie wzięte bez przekroczenia strony, które już opóźnia IRQ o instrukcję). Reguły te wynikały z modelu „próbkowanie w Fetch", więc po zmianie mogą wymagać korekty. Kryterium: testy `PendingIrqAfterCli…`, `PlpClearing…`, `RtiClearing…`, `IrqAssertedDuringTakenBranch…`, `IrqAssertedDuringPageCrossingBranch…` zielone bez zmiany ich oczekiwań.
- [x] `LatchNmiEdge`: utrata NMI w 5. cyklu wejścia IRQ/BRK i przejęcie wektora (`NmiDuringEarlyIrqEntry…`) liczą się od zatrzasku, nie od próbki; potwierdzić, że ten układ czasowy nadal pasuje do testów.
- [x] Migawka: nowe pola w `Snapshot` ([StateMachineCpuCore.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/CycleExact/StateMachineCpuCore.cs), `FormatVersion` 2 w `Cpu6502.Restore`): pola opcjonalne z domyślnym stanem „zgodnym z bieżącą linią", żeby stare zapisy się wczytywały.
- [x] Pomiar przed i po tą samą metodą (Release, najlepszy z kilku uruchomień): `Cpu6502PerformanceTests` oraz `C64PerformanceBenchmarkTests`; liczby trafiają do komunikatu commita (reguła hot path z `AGENTS.md`). Dodać znacznik `// perf-reviewed 2026-12-DD: …` przy zmienionych metodach.

Wykonanie (2026-12-10):

- Rdzeń trzyma historię próbek IRQ i zatrzasku NMI (`_irqNow/_irqH1/_irqH2`, `_nmiNow/_nmiH1/_nmiH2`). `Fetch()` używa H2 (stan z końca przedostatniego cyklu poprzedniej instrukcji), a CLI, SEI, PLP i rozgałęzienie wzięte używają H1, bo wykonują się w ostatnim cyklu. NMI obsłużone lub przejęte kasuje też historię (`ConsumeNmi`).
- Pierwszy cykl po `Reset` uznaje linie aktywne od początku za ustalone; bez tego około 15 istniejących testów, które ustawiają linię przed pierwszym `Tick`, musiałoby zmienić oczekiwania.
- Migawka: nowe pole `PollHistory` (domyślnie -1: stary zapis wczytuje się z liniami ustalonymi). Testy w `InterruptPollingTests` (nowy i stary format).
- Wynik: 201 testów rdzenia zielonych (w tym wszystkie dotychczasowe testy CLI/SEI/PLP/RTI, rozgałęzień i przejęcia wektora, bez zmiany oczekiwań), testy Apple 1, Console 6502, PET, Plus/4, VIC-20, SAP, Atari 800 (moduł), Music zielone.
- Pomiar (Release, najlepszy z 6, ta sama metoda): `Step` 5 mln instrukcji 268,8 ms przed, 260,7 po; C64 5,89 ms/klatkę przed, 5,75 po (różnica w granicach szumu), alokacje bez zmian (72,2 B/klatkę).

Weryfikacja:

```powershell
dotnet test tests/Emulation/WpfApp4.Emu.Cpu.Mos6502.Tests --nologo -v q
```

### Etap 2: dostrojenie połączenia CIA z CPU w C64

Wykonać dopiero po etapie 1, bo część rozjazdu może zniknąć sama.

- [x] Uruchomić pięć programów Lorenza i dla każdego, który nadal zawodzi, zapisać ekran oraz zgadnąć przesunięcie w taktach.
- [x] Ustalić, w którym cyklu poziom IRQ/NMI z CIA dociera do rdzenia: `C64CiaPair.RefreshIrqLine`, `C64CycleHost.SetIrqSource` / `SetNmiSource`, `SetNmiPinHigh` (zbocze opadające wywołuje `RaiseHeldNmi`) w `C64CycleMachine.cs`. Zmieniać jedną rzecz naraz i po każdej zmianie uruchamiać wszystkie 17 programów, bo opóźnienie wspólne dla IRQ i NMI wpływa na `icr01` i `cia1ta`.
- [x] Rozstrzygnąć, czy dwustopniowa widoczność IRQ starego 6526 (`_irqVisible` / `_irqPrev` w `Cia6526.cs`) nadal jest potrzebna po etapie 1. Zostawić tylko to, co jest wymagane przez `cia1ta` #05 i `icr01` (odczyt ICR), nie przez moment wejścia w przerwanie.
- [x] `irq` (długi, około 20 s): zapisać, na którym kroku się zatrzymuje; to dziś jedyny niezbadany ekran.

Wykonanie (2026-12-10):

- Połączenie CIA z CPU (`C64CiaPair`, `C64CycleHost`) i dwustopniowa widoczność IRQ starego 6526 zostały bez zmian: okazały się poprawne. Dowód: `nmi` z pominiętym BRK (zmieniony bajt startowy w kopii programu, poza repo) przechodzi wszystkie opkody od `$01` do `$FF`, więc moment dojścia NMI do rdzenia jest zgodny z prawdziwym C64.
- `nmi` i `irq` zawodziły na opkodzie `$10` (BPL, rozgałęzienie wzięte na tej samej stronie): linia aktywna w cyklu 2 miała być obsłużona dopiero po następnej instrukcji, a linia z cyklu 1 zaraz po rozgałęzieniu. Rdzeń odpytuje w takim rozgałęzieniu stan z końca cyklu 1 (`StateMachineCpuCore.Phases.Branches.cs`, zastępuje `_deferIrq` w rozgałęzieniu). Test: `TakenSamePageBranchPollsWithTheLinesOfItsFirstCycle` (IRQ i NMI, cykle 1–3).
- `nmi` na BRK (`00/5`): wektor przejmuje NMI, które było zatrzaśnięte do końca cyklu 4; NMI z cyklu 5 i późniejszego czeka na pierwszą instrukcję procedury (`ExecuteInterruptVectorLow` używa `_nmiH2`). Usunięto regułę „NMI w 5. cyklu wejścia IRQ/BRK jest tracone" z `LatchNmiEdge` (opis w HWRM §3.4): zapis z prawdziwego C64 (Lorenz `nmi`, zegar 4) pokazuje, że takie NMI nie ginie. Testy `CycleSteppedTests` przepisane na tę granicę (`NmiOnFourth…EntryCycle_ShouldStillHijack…`, `NmiOnFifth…EntryCycle…`).
- `imr` („IMR=$7F MAY NOT CLEAR INT"): bit 7 ICR i linia /IRQ są osobnym przerzutnikiem, który po wystąpieniu odmaskowanej flagi trzyma się do odczytu ICR, także po skasowaniu maski (`Cia6526._interruptHeld`, nowe pole `InterruptHeld` w `Cia6526State`, domyślnie `false`, więc stare zapisy się wczytują). Testy: `InterruptStaysUpAfterTheMaskIsClearedUntilTheRegisterIsRead` i dwa pokrewne w `Cia6526PipelineTests`.
- Wynik: 17 z 17 programów Lorenza przechodzi (około 90 s z `CIA_REF_CYCLES=60000000`). Testy rdzenia 207, C64 436 (7 pominiętych bez ROM-ów).

### Etap 3: dodatkowe programy z danymi z prawdziwych maszyn

W repozytorium VICE-testprogs (poza repo, `C:\Users\przem\source\_ciaref\VICE-testprogs`, pobrane za zgodą) są programy, które nie wymagają dalszych pobrań:

| Program | Katalog | Co sprawdza | Źródło odniesienia |
|---|---|---|---|
| `irqnmi-old.prg`, `irqnmi-new.prg` | `interrupts/irqnmi` | jednoczesny IRQ i NMI oraz CLI; zrzut porównywany ekranowo (zielone/czerwone) | zrzuty `dumpold.bin` / `dumpnew.bin` z prawdziwego C64 |
| `cia-int-irq.prg`, `cia-int-nmi.prg` (+ `-new`) | `interrupts/cia-int` | opóźnienie przerwania z CIA | README: pomiary na trzech prawdziwych maszynach |
| `irqdummy.prg` | `interrupts/irqdummy` | dummy-odczyty sekwencji przerwania z PC, nie z PC+1 | zielony border = sukces |
| `branchquirk-*.prg` | `interrupts/branchquirk` | IRQ/NMI a rozgałęzienie wzięte | zrzuty `dumpold/dumpnew` |
| `ackcia*.prg`, `ackraster.prg` | `interrupts/irqnoack` | niepotwierdzone źródło IRQ po RTI/PLP/CLI | opis w readme |
| `irqdelay`, `reload0`, `timerbasics`, … | `CIA/` | dalsze zachowania CIA | zależnie od programu |

- [x] Harness: `C64CiaReferenceSuiteTests` zostaje dla Lorenza, obok jest `C64ReferenceProgramTests` (wspólny loader `C64ReferenceProgram`). Kryterium z kodu programów: po zakończeniu ramka ma kolor 5 (zielony), 2 lub 10 oznacza porażkę. Zapis do `$D7FF` nie jest widoczny w maszynie (okno VIC), więc test czyta kolor ramki; program kończący pętlą `jmp *` jest wykrywany po PC, `branchquirk` (kończy `rts`) po ostatnim kolorze ramki.
- [x] Zmienna `VICE_TESTPROGS_DIR` (korzeń repozytorium VICE-testprogs); bez niej i bez ROM-ów test kończy się od razu.
- [x] Wynik (10 z 10 przechodzi): `irqnmi-old`, `irqdummy`, `branchquirk-old`, `branchquirk-nmiold`, `ackcia`, `ackcia2`, `ackcia3` na 6526 oraz `irqnmi-new`, `branchquirk-new`, `branchquirk-nminew` na 6526A (`C64CycleMachine.Create(..., ciaRevision:)`, oba CIA tej samej wersji; w tym kodzie ten parametr jest dostępny tylko z testów, panel i MCP go nie wystawiają).
- [x] Błąd znaleziony przez `ackcia*`: odczyt `$D019` kasował zatrzask przerwania VIC-II, a kasuje go dopiero zapis jedynki. Poprawione w `C64VicIIRegisters.ReadIrqStatus`, test w `C64LightPenTests`.
- [ ] Nie uruchomione: `ackraster` (przy poprawnym działaniu nie kończy się), `cia-int` (brak automatycznego kryterium: README z pomiarami na pięciu maszynach i zapisy analizatora logicznego), `nmitest` (klawisz RESTORE, brak kryterium), `irqdma` i katalog `CIA/` (nie przejrzane).

### Etap 4: dokumentacja

- [ ] [machines-roadmap.md](../machines-roadmap.md): zmienić wpis „CPU: rozpoznawanie NMI" i wpis „CIA: potok timera" na stan po naprawie; wpisać, które z 17 programów Lorenza przechodzą.
- [ ] [chip-inventory.md](../chip-inventory.md) i [amiga-chip-status.md](../amiga-chip-status.md): zaktualizować, jeśli zmienia się model widoczności IRQ w CIA.
- [ ] `pwsh -File scripts/emulation-checklist.ps1 report -Machine c64`: sprawdzić, czy jakaś zdolność zmienia status; jeśli tak, `set` i `validate` (zasady z `AGENTS.md`, „Emulation Docs Sync").
- [ ] `pwsh -NoProfile -File scripts/validate-docs.ps1`.
- [ ] Ten plan oznaczyć jako zakończony i dodać odnośnik do dokumentu funkcji.

### Etap 5: regresja na pozostałych maszynach

Rdzeń jest wspólny. Zmiana momentu przerwania dotyka każdej maszyny, która go używa: Apple 1, Atari 800, C64, Console 6502, PET, Plus/4, VIC-20, odtwarzacze SID i SAP, napęd 1541 (`Cbm.Hosting`).

- [ ] Uruchomić testy wszystkich tych projektów i porównać z wynikiem sprzed zmiany; każdy nowy czerwony test rozpatrzyć osobno (stary test mógł utrwalać zachowanie „za wcześnie").
- [ ] Odtwarzacze SID i SAP: testy czasu (`SidPlayerTimingTests` i analogiczne) mogą się przesunąć o cykl; sprawdzić, czy przesunięcie jest zgodne ze sprzętem.
- [ ] Nie zmieniać oczekiwań istniejących testów bez wskazania źródła (zasada wierności sprzętowi w `AGENTS.md`).

## Ryzyka

- Wspólny rdzeń: błąd w etapie 1 zepsuje kilka maszyn naraz (etap 5 jest po to).
- Kompensacje w CIA i hoście C64 zostały dostrojone do obecnego (spóźnionego) próbkowania. Po etapie 1 część Lorenza, która dziś przechodzi, może zawieść. Dlatego po każdej zmianie uruchamiać wszystkie 17 programów, nie tylko pięć.
- Hot path: każdy cykl CPU. Dwie kopie `bool` powinny być niezauważalne, ale wymagają pomiaru, nie założenia.
- Offset NMI względem odpytywania: wymaga programów z danymi z prawdziwych maszyn (etap 3), bo reguła z NESdev dotyczy 2A03/6502, a nie ma tu pomiaru z 6510 na tym samym układzie czasowym.

## Uruchamianie programów testowych

Bez ROM-ów, zawsze:

```powershell
dotnet test tests/Emulation/WpfApp4.Emu.Cpu.Mos6502.Tests --nologo -v q --filter "FullyQualifiedName~InterruptPollingTests"
```

Z prawdziwym KERNAL-em (ROM-y w `roms/c64`, nigdy w repozytorium) i pakietem Lorenza:

```powershell
$env:CIA_REF_DIR = "C:\Users\przem\source\_ciaref\VICE-testprogs\general\Lorenz-2.15\src"
$env:CIA_REF_CYCLES = "60000000"
dotnet test tests/Emulation/WpfApp4.Emu.Machines.C64.Tests --nologo -v q --filter "FullyQualifiedName~C64CiaReferenceSuiteTests"
```

Testy z ROM-ami są wolne (łącznie około 90 s dla 17 programów).

## MCP

Zmiana nie dodaje funkcji widocznej dla użytkownika. Weryfikacja w działającej aplikacji: `emulator_control` na maszynie `c64` (`send_text`, ekran przez `screen_screenshot`), po zakończeniu etapu 1 i 2, żeby sprawdzić, że uruchamianie gier i demek z przerwaniami rastra nie uległo zmianie.

## Powiązane materiały

- [machines-roadmap.md](../machines-roadmap.md): wpisy „CPU: rozpoznawanie NMI" i „CIA: potok timera".
- [chip-inventory.md](../chip-inventory.md), [amiga-chip-status.md](../amiga-chip-status.md).
- NESdev wiki, „CPU interrupts"; MOS Hardware Manual §3.4 (próbkowanie przerwań).
- Testy: [InterruptPollingTests.cs](../../../tests/Emulation/WpfApp4.Emu.Cpu.Mos6502.Tests/InterruptPollingTests.cs), [C64CiaReferenceSuiteTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.C64.Tests/Machines/C64CiaReferenceSuiteTests.cs).
