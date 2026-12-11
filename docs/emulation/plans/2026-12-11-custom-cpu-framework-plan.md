# Custom CPU, pilot 8080/8085: plan wdrożenia

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Cel:** Wspólna klasa bazowa dla nowych procesorów (konfiguracja + tabela opkodów + punkty nadpisania) oraz pilot: 8080 zbudowane na niej i 8085 jako jej wariant, z dowodem poprawności (test różnicowy względem istniejącego `Cpu8080`) i wydajności (benchmark).

**Architektura:** `CpuBase<TSelf, TConfig>` (CRTP) wykonuje fetch, dispatch przez tabelę wskaźników do funkcji i naliczanie cykli. Wariant to klasa dziedzicząca, która w `Configure` podmienia wpisy tabeli i nadpisuje metody wirtualne tam, gdzie zmienia się zachowanie wspólnej ścieżki.

**Stos:** C# 14 / .NET 10, xUnit, `WpfApp4.Emu.Abstractions` (`ICpuCore`, `IBus`, `IPortBus`, `IInterruptible`, `IDebuggableCpu`, `CpuSnapshot`).

**Spec:** [2026-12-11-custom-cpu-framework-design.md](../specs/2026-12-11-custom-cpu-framework-design.md)

**Stan:** plan. Aktualizacja: 2026-12-11. Zadania 1-7 wykonane, zadanie 8: dokument [custom-cpu-framework.md](../custom-cpu-framework.md) i wpisy w indeksach gotowe; pełna weryfikacja rozwiązania (`dotnet build` i `dotnet test WpfApp4.slnx`) oczekuje na kontrolera, więc plan nie jest jeszcze oznaczony jako zakończony.

## Ograniczenia globalne

- Zależności tylko w dół; projekty w `src/Emulation` bez WPF. Wersje pakietów tylko w `Directory.Packages.props`.
- Gorąca pętla (`Step`, handlery opkodów) bez alokacji: bez LINQ, domknięć, boksowania, `string`/`List`, zdarzeń i logowania na instrukcję. Marker `// perf-reviewed YYYY-MM-DD: <co zrobiono; zmierzone X -> Y>` na klasie lub metodzie, skrót ze znanym sufitem to `// perf-todo: <sufit i droga ulepszenia>`.
- Reguła tabela czy metoda wirtualna z projektu: zmiana przypisania opkodu to wpis w tabeli; zmiana zachowania wewnątrz wspólnej ścieżki to metoda wirtualna; rozstrzyga pomiar.
- Klasy wariantów `sealed`. Istniejące rdzenie (`Cpu8080`, 6502, Z80, 68000, x86) nie są zmieniane ani przepisywane; wyniki ich testów mają pozostać bez zmian.
- Próg wydajności pilota: czas 1 mln kroków pętli `JMP 0000h` i programu mieszanego nie większy niż 1,5 × czas istniejącego `Cpu8080` (to samo urządzenie, Release, najlepszy z pięciu przebiegów), 0 B alokacji w pętli.
- Kod i komentarze bez persony; dokumentacja po polsku wg [standardu](../../documentation-standard.md).
- Nie commituj ani nie pushuj, dopóki użytkownik o to nie poprosi. Kroki „Punkt kontrolny" kończą się zielonym buildem i testami. Gdy użytkownik poprosi o commit, komunikat kończy się linią `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.
- Weryfikacja: `dotnet build WpfApp4.slnx --nologo -v minimal` (0 ostrzeżeń i błędów w nowych projektach; 2 ostrzeżenia CA1861 w `Vic20.Tests` są cudze), `dotnet test <projekt> --no-build --nologo -v minimal`. Pełny `dotnet test WpfApp4.slnx` trwa ok. 7 minut; tylko na końcu zadania 8.
- Programy testowe poza repo: `cpudiag.bin`, `zexdoc.com` w `E:\emulators\cpu-vibe-008\data` (zmienna środowiskowa `CPUREF_DIR`, domyślnie ta); testy pomijają się, gdy brak plików. Nigdy nie kopiuj ich do repo.

## Fokus przeglądu

1. Nieznany lub niezarejestrowany opkod: zdefiniowane zachowanie (NOP z naliczeniem cykli albo jawna pułapka), nigdy `NullReference` ani wskaźnik pusty. (zad. 2)
2. Przerwanie w trakcie opóźnienia po `EI`, w stanie `HLT` i przy PC = `$FFFF`: zgodne z `Cpu8080` (zawijanie PC). (zad. 4, 5)
3. `Capture`/`Restore` w środku sekwencji (po `EI`, w `HLT`, z oczekującym przerwaniem) zachowuje stan podklasy 8085 (maski RST, SID/SOD). (zad. 6)
4. Dwie instancje tego samego typu CPU i dwie różnych podklas nie dzielą mutowalnej tabeli: tabela jest budowana raz dla typu, tylko do odczytu po konstruktorze. (zad. 2)
5. Nadpisanie opkodu poza konstruktorem (`Configure` wywołane później) jest odrzucone z czytelnym błędem. (zad. 2)

---

## Mapa plików

| Projekt (nowy) | Odpowiedzialność |
|---|---|
| `src/Emulation/WpfApp4.Emu.Cpu.Framework` | `CpuBase<TSelf, TConfig>`, `CpuConfig`, `OpcodeTable<TSelf>`, kontrakty rejestrów i snapshotu |
| `src/Emulation/WpfApp4.Emu.Cpu.I8085` | `Intel8080Cpu` (8080 na bazie) i `Intel8085Cpu` (wariant) |
| `tests/Emulation/WpfApp4.Emu.Cpu.Framework.Tests` | testy bazy na minimalnym CPU testowym |
| `tests/Emulation/WpfApp4.Emu.Cpu.I8085.Tests` | testy 8080/8085, test różnicowy, `zexdoc`/`cpudiag`, benchmark |

Zmieniane istniejące pliki: `WpfApp4.slnx`, `docs/architecture.md`, `docs/README.md`, `docs/emulation/machines-roadmap.md` (tylko wzmianka o mechanizmie, bez nowej maszyny). Wzorce: istniejące projekty `WpfApp4.Emu.Cpu.I8080` (csproj, atrybucja licencji tabeli cykli) i `Cpu8080.cs`.

---

### Zadanie 1: Szkielet projektów i `CpuBase`

**Pliki:**
- Utwórz: dwa projekty `src` i dwa projekty `tests` z tabeli (styl `WpfApp4.Emu.Cpu.I8080.csproj`, `Optimize` true; testy jak `WpfApp4.Emu.Cpu.I8080.Tests.csproj`); `Framework/CpuConfig.cs`, `Framework/CpuBase.cs`
- Zmień: `WpfApp4.slnx`
- Test: `tests/Emulation/WpfApp4.Emu.Cpu.Framework.Tests/CpuBaseTests.cs` oraz mały CPU testowy `TestCpu.cs` w tym samym projekcie (2–3 opkody: `NOP`, `INC A`, `HLT`)

**Interfejsy:**
- Produkuje: `public abstract record CpuConfig(string Name, int OpcodeCount)`.
- Produkuje: `public abstract class CpuBase<TSelf, TConfig> : IDebuggableCpu, IInterruptible where TSelf : CpuBase<TSelf, TConfig> where TConfig : CpuConfig` z konstruktorem `protected CpuBase(TConfig config, IBus bus)`, właściwościami `Config`, `Name`, `TotalCycles`, `Halted` (`protected set`), `ProgramCounter`, metodami `Reset()`, `CpuStepResult Step()`, `Capture()`/`Restore(CpuSnapshot)`, `SetIrq(bool)`, `RaiseNmi()`, oraz punktami nadpisania `protected virtual void OnReset()`, `protected virtual byte[] CaptureExtra()` i `protected virtual void RestoreExtra(byte[] data)`, `protected byte Fetch()` (czyta z magistrali, `PC++` z zawijaniem 16-bitowym).
- Konsumuje: `ICpuCore`, `IBus`, `IInterruptible`, `IDebuggableCpu`, `CpuStepResult`, `CpuSnapshot` z `WpfApp4.Emu.Abstractions` (sprawdź dokładny kształt `IDebuggableCpu` w `Cpu8080.cs`: `Registers`, `GetRegister`, `SetRegister`).

- [ ] **Krok 1: Napisz testy** `CpuBaseTests` (na `TestCpu`): `Step_Executes_Nop_And_Advances_Pc_And_Cycles` (NOP: PC+1, `TotalCycles` +4); `Fetch_Wraps_At_FFFF`; `Hlt_Sets_Halted_And_Step_Still_Consumes_Cycles`; `Reset_Clears_State_And_Calls_OnReset`; `Capture_Restore_Roundtrips_Base_And_Extra_State` (stan podklasy przez `CaptureExtra`/`RestoreExtra`); `Restore_Rejects_Snapshot_Of_Other_Cpu_Name`.
- [ ] **Krok 2: Uruchom** `dotnet test tests/Emulation/WpfApp4.Emu.Cpu.Framework.Tests --nologo -v minimal`; oczekiwane: nie kompiluje się (czerwone).
- [ ] **Krok 3: Zaimplementuj** `CpuConfig`, `CpuBase`, `TestCpu` i dodaj projekty do `WpfApp4.slnx`. Na tym etapie dispatch to prosty `switch` w `TestCpu` lub tymczasowa tabela; właściwa tabela w zadaniu 2.
- [ ] **Krok 4: Uruchom testy**; oczekiwane: zielone. Build solucji bez ostrzeżeń w nowych projektach.
- [ ] **Krok 5: Punkt kontrolny.**

### Zadanie 2: Tabela opkodów i mechanizm nadpisania

**Pliki:**
- Utwórz: `Framework/OpcodeTable.cs`
- Zmień: `Framework/CpuBase.cs` (dispatch przez tabelę), `TestCpu.cs`
- Test: `CpuBase` testy w `OpcodeTableTests.cs`

**Interfejsy:**
- Produkuje: `public sealed class OpcodeTable<TSelf>` z `delegate*<TSelf, int>` jako typem handlera (zwraca cykle dodatkowe ponad podstawę) i metodami `void Set(byte opcode, delegate*<TSelf, int> handler, byte baseCycles)`, `void Seal()`; po `Seal()` `Set` rzuca `InvalidOperationException`. Jeśli ograniczenia składni tablic wskaźników na funkcje (`delegate*` w tablicy generycznej) uniemożliwiają taką wersję, zastosuj `static` metody w tablicy `delegate*` na pamięci niezarządzanej lub tablicę delegatów buforowanych bez alokacji w pętli i opisz wybór w raporcie.
- Produkuje: w `CpuBase`: `protected abstract void Configure(OpcodeTable<TSelf> table)` wywoływane raz na typ (statyczna, zapieczętowana tabela per `TSelf`), `protected virtual int OnUnknownOpcode(byte opcode)` (domyślnie: 4 cykle, brak zmiany stanu).
- Reguła: tablica wpisów jest współdzielona przez wszystkie instancje typu; tworzona w statycznym inicjalizatorze przez `Configure` na prototypie; tylko do odczytu po `Seal()`.

- [ ] **Krok 1: Napisz testy** `OpcodeTableTests`: `Handler_Registered_For_Opcode_Is_Called_And_Cycles_Counted`; `Unknown_Opcode_Uses_OnUnknownOpcode_Default_4_Cycles` (fokus 1); `Subclass_Overrides_Single_Entry_Without_Affecting_Parent_Type` (dwie klasy: bazowa i wariant, wariant podmienia jeden opkod, oba w tym samym teście, bazowa zachowuje stare zachowanie; fokus 4); `Set_After_Seal_Throws_InvalidOperationException` (fokus 5); `Two_Instances_Of_Same_Type_Do_Not_Share_Registers`; `Dispatch_Does_Not_Allocate` (`GC.GetAllocatedBytesForCurrentThread` po rozgrzewce, 100 000 kroków, 0 B).
- [ ] **Krok 2–4:** czerwone, implementacja, zielone.
- [ ] **Krok 5: Punkt kontrolny.**

### Zadanie 3: `Intel8080Cpu`: rejestry, transfery, ALU, stos

**Pliki:**
- Utwórz: `src/Emulation/WpfApp4.Emu.Cpu.I8085/Intel8080Cpu.cs` (część 1; `partial`), `Intel8080Config.cs`, `Intel8080Cpu.Alu.cs`
- Test: `tests/Emulation/WpfApp4.Emu.Cpu.I8085.Tests/Intel8080AluTests.cs`

**Interfejsy:**
- Produkuje: `public record Intel8080Config : CpuConfig` z tabelą cykli (256 bajtów; wartości dokładnie jak `OpcodeCycles` w `src/Emulation/WpfApp4.Emu.Cpu.I8080/Cpu8080.cs` i atrybucją licencji MIT jak w tamtym projekcie) i stałymi flag (`Sign 0x80, Zero 0x40, AuxiliaryCarry 0x10, Parity 0x04, Carry 0x01, FixedFlags 0x02`).
- Produkuje: `public class Intel8080Cpu : CpuBase<Intel8080Cpu, Intel8080Config>` (nie `sealed`, bo dziedziczy 8085) z konstruktorem `Intel8080Cpu(IBus bus, IPortBus ports)` i `Name` równym „Intel 8080"; publiczne `GetRegister`/`SetRegister` o tych samych nazwach co `Cpu8080` (`A,B,C,D,E,H,L,SP,PC,F,S,Z,AC,P,CY`); `Registers` jak w `Cpu8080`.
- Zakres tego zadania: `MOV`, `MVI`, `LXI`, `INR/DCR`, `INX/DCX`, `DAD`, ALU (`ADD,ADC,SUB,SBB,ANA,XRA,ORA,CMP` i warianty natychmiastowe), `DAA`, rotacje, `CMA,STC,CMC`, `LDA/STA/LHLD/SHLD/LDAX/STAX`, `XCHG`, `XTHL`, `SPHL`, `PCHL`, `PUSH/POP`. Flagi i cykle identyczne jak w `Cpu8080`. Pozostałe opkody (sterowanie, I/O, przerwania) w zadaniu 4: do tego czasu trafiają do `OnUnknownOpcode`.

- [ ] **Krok 1: Napisz testy** `Intel8080AluTests` (odpowiedniki testów z `Cpu8080Tests.cs`, ale na nowym CPU): `MovMviLxi_ShouldLoadRegisters`; `AddAdc_ShouldSetAuxiliaryCarry`; `Daa_ShouldAdjustBcd`; `PushPopPsw_ShouldRoundTripFlags`; `Cycles_ShouldMatchDocumentedTable` (Theory dla opkodów z tabeli zad. 3). Przepisz asercje z `Cpu8080Tests.cs`; nie kopiuj kodu produkcyjnego, tylko oczekiwane wartości.
- [ ] **Krok 2–4:** czerwone, implementacja (handlery jako `static` metody w tabeli; flagi przez pola, bez alokacji), zielone.
- [ ] **Krok 5: Punkt kontrolny.**

### Zadanie 4: `Intel8080Cpu`: sterowanie, I/O, przerwania

**Pliki:** `Intel8080Cpu.Control.cs`; test `Intel8080ControlTests.cs`, `Intel8080DifferentialTests.cs`.

**Zakres:** `JMP/CALL/RET` i warianty warunkowe (dodatek +6 cykli przy zajętym warunkowym `CALL`/`RET`), `RST`, `NOP`, `HLT`, `EI` z opóźnieniem o jedną instrukcję, `DI`, `IN`/`OUT` przez `IPortBus` (adres portu w obu bajtach jak w `Cpu8080.FetchPort`), nieudokumentowane aliasy 8080 (`CB`→`JMP`, `D9`→`RET`, `DD/ED/FD`→`CALL`, `08/10/18/20/28/30/38`→`NOP`), przerwania `SetIrq`, `RaiseInterrupt(byte opcode)`, `RaiseInterrupt(byte opcode, params byte[] operands)` (bajty z magistrali danych zamiast z pamięci spod PC), `Halted` zgodne z `Cpu8080`. Konstruktor i `Name` bez zmian.

- [ ] **Krok 1: Napisz testy** `Intel8080ControlTests`: `CallRet_ShouldUseStack`; `Ei_ShouldDelayInterruptUntilFollowingInstruction`; `Hlt_ShouldHaltUntilInterrupt`; `InOut_ShouldUsePortBus`; `UndocumentedAlias_ShouldJump` i `UndocumentedCallAlias_ShouldPushReturnAddress` (Theory jak w `Cpu8080Tests`); `Interrupt_ShouldTakeOperandsFromDataBus_NotFromMemoryAtPc`; `ProgramCounter_ShouldWrap_WhenOpcodeFetchStartsAtFFFF` (fokus 2); `Interrupt_At_Hlt_Resumes_After_Halt` (fokus 2). `Intel8080DifferentialTests.Random_Programs_Match_Reference_Cpu8080`: dla 200 ziarn (deterministyczny `Random(seed)`), program 4 KiB losowych bajtów w identycznej pamięci dla obu CPU (zamień opkody `HLT` na `NOP`, żeby program nie stał), krokuj po 2000 instrukcji i po każdym kroku porównaj `A,B,C,D,E,H,L,SP,PC,F`, `TotalCycles`, wynik `Step().Cycles` i całą pamięć na końcu.
- [ ] **Krok 2–4:** czerwone, implementacja, zielone; test różnicowy zielony dla wszystkich 200 ziaren.
- [ ] **Krok 5: Punkt kontrolny.**

### Zadanie 5: Programy referencyjne i wydajność 8080

**Pliki:** test `Intel8080ReferenceProgramTests.cs`, `Intel8080PerformanceTests.cs`.

**Zakres:** `cpudiag.bin` (CP/M, ładowany od `$0100`, sukces: tekst „CPU IS OPERATIONAL" na wyjściu BDOS), `zexdoc.com` (CP/M `.com`; opcjonalnie, tylko gdy jest czas: wyjście oczekiwane zgodne z wynikiem referencyjnym `Cpu8080`); minimalny stub BDOS (`CALL 5`: funkcje 2 i 9) w teście. Benchmark: ten sam kształt co `Cpu8080PerformanceTests` (1 mln kroków `JMP 0000h`, rozgrzewka 10 przebiegów, 5 próbek, najlepsza z pięciu, alokacje) i drugi test na programie mieszanym; oba na obu CPU w jednym teście dla porównania.

- [ ] **Krok 1: Napisz testy:** `CpuDiag_Prints_Operational_Message` (pomijany bez plików); `ZexDoc_Output_Matches_Reference_Cpu8080` (pomijany bez plików, ograniczony do podzbioru lub z limitem czasu 5 min); `Jmp_Loop_Time_Within_1_5x_Of_Cpu8080_And_Zero_Alloc`; `Mixed_Program_Time_Within_1_5x_Of_Cpu8080_And_Zero_Alloc`.
- [ ] **Krok 2: Uruchom testy w Release:** `dotnet test tests/Emulation/WpfApp4.Emu.Cpu.I8085.Tests -c Release --nologo -v minimal`; oczekiwane: zielone; liczby zapisz w raporcie.
- [ ] **Krok 3: Jeśli próg 1,5 × jest przekroczony:** wg reguły z projektu zamień wskazane wpisy tabeli na metodę wirtualną lub odwrotnie, zmierz przed i po tą samą metodą i dodaj marker `perf-reviewed` z liczbami. Jeśli nadal przekroczony, zgłoś BLOCKED z pomiarami (decyzja o podejściu B należy do użytkownika).
- [ ] **Krok 4: Punkt kontrolny.**

### Zadanie 6: `Intel8085Cpu` jako wariant

**Pliki:** `src/Emulation/WpfApp4.Emu.Cpu.I8085/Intel8085Cpu.cs`, `Intel8085Config.cs`; test `Intel8085Tests.cs`.

**Interfejsy:** `public sealed class Intel8085Cpu : Intel8080Cpu` z konstruktorem `Intel8085Cpu(IBus bus, IPortBus ports)`, `Name` „Intel 8085", właściwościami `SidInput { get; set; }` (bool, linia SID), `SodOutput { get; }` (bool), maskami przerwań `Rst55Masked`, `Rst65Masked`, `Rst75Masked` (bool, tylko do odczytu) oraz `Intel8085Config : Intel8080Config` z nazwą i tablicą cykli 8085.

**Zachowanie** (źródło: Intel MCS-85 User's Manual; cytuj w komentarzu): `RIM` (`0x20`) ładuje do A: bity 0–2 maski RST 5.5/6.5/7.5, bit 3 `IE`, bity 4–6 oczekujące RST 5.5/6.5/7.5, bit 7 `SID`; `SIM` (`0x30`) według A: bity 0–2 ustawiają maski, bit 3 włącza zmianę masek, bit 4 kasuje oczekujący RST 7.5, bit 6 włącza zapis `SOD`, bit 7 to wartość `SOD`; przerwania `TRAP` (nieoddzielnie maskowane, wektor `0024h`), RST 7.5 (`003Ch`, wyzwalane zboczem), RST 6.5 (`0034h`), RST 5.5 (`002Ch`) i `INTR`; priorytet TRAP > 7.5 > 6.5 > 5.5 > INTR; różnice cykli 8085 względem 8080 w tablicy konfiguracji (wartości z MCS-85 manual, tylko dla opkodów, w których się różnią); `RIM` i `SIM` zastępują aliasy `NOP` 8080 na opkodach `0x20` i `0x30` przez wpis w tabeli; reszta zachowania dziedziczona. Klasa nie kopiuje ciała 8080.

- [ ] **Krok 1: Napisz testy** `Intel8085Tests`: `Rim_Loads_Masks_Ie_Pending_And_Sid` (każdy bit); `Sim_Sets_Masks_And_Sod`; `Sim_Mask_Bits_Ignored_When_Bit3_Clear`; `Rst75_Is_Edge_Triggered_And_Cleared_By_Sim_Bit4`; `Trap_Is_Not_Maskable_And_Has_Highest_Priority`; `Priority_Rst75_Over_Rst65_Over_Rst55`; `Cycle_Table_Differs_From_8080_Only_For_Documented_Opcodes` (lista opkodów z 8085, w których cykle się różnią, z manuala); `Intel8085Cpu_Does_Not_Duplicate_8080_Execute_Body` (przegląd w teście strukturalnym: klasa `Intel8085Cpu` ma co najwyżej 120 linii, sprawdzane przez liczenie linii pliku źródłowego w teście); `Capture_Restore_Keeps_Masks_And_Sod` (fokus 3, przez `CaptureExtra`/`RestoreExtra`); `Differential_Matches_Intel8080Cpu_For_Common_Opcodes` (jak w zad. 4, ale z wyłączeniem `0x20/0x30` i opkodów o innych cyklach).
- [ ] **Krok 2–4:** czerwone, implementacja, zielone.
- [ ] **Krok 5: Punkt kontrolny.**

### Zadanie 7: Pomiar reguły „tabela czy metoda wirtualna"

**Pliki:** `tests/Emulation/WpfApp4.Emu.Cpu.I8085.Tests/DispatchStrategyBenchmarkTests.cs`; wpis wyników do dokumentu zadania 8.

**Zakres:** dla jednego i tego samego zachowania (np. dodatkowy cykl `CALL` zajętego warunku w 8085 kontra 8080) zmierz dwa warianty: podmiana wpisu w tabeli i nadpisanie metody wirtualnej; Release, najlepszy z pięciu, ta sama metoda; wyniki (ms na 1 mln instrukcji i bajty alokacji) zapisz w komentarzu `perf-reviewed` przy klasie i w dokumencie zad. 8. To jest dowód reguły z projektu; jeśli pomiar ją obali, zaproponuj korektę reguły w raporcie.

- [ ] **Krok 1: Napisz testy** (Trait `Performance`): `Table_Override_Vs_Virtual_Override_Cost_Is_Measured_And_Zero_Alloc` (asercja tylko 0 B; czasy są raportowane przez `ITestOutputHelper`, nie asercją).
- [ ] **Krok 2–3:** uruchom w Release, zapisz liczby. **Krok 4: Punkt kontrolny.**

### Zadanie 8: Dokumentacja i pełna weryfikacja

**Pliki:** utwórz `docs/emulation/custom-cpu-framework.md`; zmień `docs/architecture.md`, `docs/README.md`, ten plan i projekt (stan), `docs/emulation/machines-roadmap.md` (jedno zdanie o mechanizmie).

- [ ] **Krok 1: Napisz dokument** wg [standardu](../../documentation-standard.md): cel i zakres, stan (`obowiązuje`), jak zdefiniować CPU (konfiguracja, tabela, metody wirtualne, reguła wyboru z pomiarami), pilot 8080/8085 i jego ograniczenia (czego nie pokrywa: nieudokumentowane flagi X5/V i opkody 8085 `DSUB, ARHL, RDEL, LDHI, LDSI, SHLX, LHLX, JNK, JK, RSTV`, jeśli nie zostały zaimplementowane), wyniki testów różnicowych i benchmarku, MCP (brak: osobny krok), powiązane materiały.
- [ ] **Krok 2: Dopisz** wzmiankę w `architecture.md` (warstwa `Emu.Cpu.Framework`) i w `docs/README.md`.
- [ ] **Krok 3: Pełna weryfikacja:** `dotnet build WpfApp4.slnx --nologo -v minimal`, `dotnet test WpfApp4.slnx --no-build --nologo -v minimal` (ok. 7 minut), `pwsh -NoProfile -File scripts/validate-docs.ps1`.
- [ ] **Krok 4: Raport:** co sprawdzono, co nie; nie commituj bez prośby.

---

## Kryteria ukończenia

- Baza `CpuBase` z tabelą opkodów i punktami nadpisania, bez alokacji w pętli.
- `Intel8080Cpu` zgodny z `Cpu8080` w teście różnicowym i testach 8080; `Intel8085Cpu` jako cienki wariant z RIM/SIM i przerwaniami.
- Czas pilota w granicach 1,5 × istniejącego rdzenia, wyniki pomiaru i reguły tabela/wirtualna w dokumencie.
- Build bez ostrzeżeń w nowych projektach, testy zielone, dokumentacja zsynchronizowana.
