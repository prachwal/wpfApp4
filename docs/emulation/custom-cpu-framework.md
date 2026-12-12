# Mechanizm Custom CPU (CpuBase, tabela opkodów, pilot 8080/8085)

## Cel i zakres

Wspólna baza do budowania nowych procesorów jako klas: stała konfiguracja, tabela opkodów ze wskaźnikami do funkcji i punkty nadpisania, w których wariant (rewizja, klon) zmienia tylko to, co się różni. Dokument opisuje działający mechanizm, jego pilota (Intel 8080 na bazie oraz Intel 8085 jako wariant), pomiary reguły wyboru oraz znane luki.

Nie obejmuje: istniejących rdzeni (`Cpu.Mos6502`, `Cpu.Z80`, `Cpu.I8080`, `Cpu.M68000`, x86), które nie są zmieniane ani przepisywane; zewnętrznego opisu CPU w JSON lub DSL; edytora w UI. Decyzje i podejścia odrzucone są w [projekcie](specs/2026-12-11-custom-cpu-framework-design.md), kolejność prac w [planie](plans/2026-12-11-custom-cpu-framework-plan.md).

## Stan

obowiązuje. Zaimplementowane są baza, tabela opkodów i pilot (kod w `src/Emulation/WpfApp4.Emu.Cpu.Framework` i `src/Emulation/WpfApp4.Emu.Cpu.I8085`). Żadna maszyna jeszcze z tego mechanizmu nie korzysta; `Cpu.I8080` i `Cpu8080` pozostają rdzeniem produkcyjnym.

## Jak zdefiniować CPU

Źródłem prawdy są typy w `Emu.Cpu.Framework`: `CpuConfig`, `CpuBase<TSelf, TConfig>` i `OpcodeTable<TSelf>`. Poniżej skrót, nie kopia API.

1. **Konfiguracja.** Rekord dziedziczący po `CpuConfig(string Name, int OpcodeCount)`; trzyma stały kształt procesora (nazwa używana w migawkach, liczba opkodów do 256, tabela cykli, maski flag). Przykład: `Intel8080Config`, a dla wariantu `Intel8085Config` (ta sama lista opkodów, inna tablica cykli). `Config` musi być stały dla typu CPU, bo tabela opkodów jest budowana z konfiguracji pierwszej instancji.
2. **Klasa CPU.** `CpuBase<TSelf, TConfig>` jest generyczna rekurencyjnie: `TSelf` to typ wariantu albo jego przodka (konstruktor odrzuca inny typ). Klasa podaje rejestry (`Registers`, `GetRegister`, `SetRegister`) i woła bazowy konstruktor z konfiguracją i magistralą. Baza daje `Step`, `Reset`, `Capture`/`Restore`, `SetIrq`, `RaiseNmi`, `TotalCycles`, `Halted`, `ProgramCounter` oraz `Fetch` (PC z zawijaniem 16-bitowym).
3. **Tabela opkodów.** `Configure(OpcodeTable<TSelf>)` wywołuje `table.Set(opcode, &Handler, baseCycles)`. Handler to `static int Handler(TSelf cpu)` (`delegate*<TSelf, int>`) i zwraca cykle **dodatkowe** ponad `baseCycles` (np. zajęty skok warunkowy); pełny koszt kroku to `baseCycles + wynik handlera`. Opkod bez wpisu trafia do `OnUnknownOpcode` (domyślnie 4 cykle, bez zmiany stanu). Jeden handler może obsłużyć grupę opkodów: `CurrentOpcode` zawiera opkod właśnie wykonywanej instrukcji (MOV, ALU, INR/DCR rejestrowane w pętlach).
4. **Tabela dla typu.** Baza buduje jedną zapieczętowaną tabelę na konkretny typ (słownik po `GetType()`), więc wariant ma własną i nie psuje tabeli klasy bazowej. `Configure` wywołuje się raz, na pierwszej instancji typu, wirtualnie z konstruktora: nie wolno w nim używać stanu instancji. `Set` po zapieczętowaniu rzuca `InvalidOperationException`. W `Step` nie ma słowników ani alokacji.
5. **Wariant.** Klasa `sealed` (poza przodkiem, który ma potomka) woła `base.Configure(table)` i podmienia wybrane wpisy. Statyczny handler wariantu dostaje typ bazowy, więc stan, do którego sięga, musi być `public` lub `internal` w tym samym zestawie (C# nie pozwala na `protected` przez instancję typu bazowego, CS1540).
6. **Punkty nadpisania** (metody wirtualne wołane ze wspólnej ścieżki):
   - `TryServiceInterrupt(out int cycles)`: wołane na początku `Step` tylko przy wystawionym IRQ lub zgłoszonym NMI; wariant sam decyduje, czy przerwanie jest dozwolone, obsługuje je (stos, wektor, `ExecuteOpcode`) i zwraca koszt; wtedy krok nie wykonuje instrukcji.
   - `RaiseNmi()`: wariant może mieć własny stan żądania (8085: impuls TRAP).
   - `Halted` (getter wirtualny): 8080 i 8085 zatrzymanie kończą dozwolonym przerwaniem; `Step`, migawka i reset korzystają z surowej flagi, nie z właściwości.
   - `OnUnknownOpcode`, `OnReset`, `OnRestored` (po przywróceniu stanu bazy, np. do przeliczenia bramki przerwań), `CaptureExtra` i `RestoreExtra` (stan podklasy dołączany do migawki; `null` z `CaptureExtra` oznacza pustą tablicę, a `Restore` wywołuje `RestoreExtra` przed zapisem pól bazy, więc wyjątek nie zostawia stanu w połowie przywróconego).
7. **Migawka.** Format wersji 1 (binarny nagłówek: cykle, PC, flagi halted/irq/nmi, długość części podklasy, potem `CaptureExtra`); `Restore` odrzuca inną nazwę CPU, wersję i niezgodny rozmiar (`ArgumentException`).

### Reguła wyboru: wpis w tabeli czy metoda wirtualna

- Zmiana **przypisania opkodu** (wariant dodaje lub podmienia kilka opkodów): wpis w tabeli (`Configure`). 8085 tak robi dla RIM, SIM, EI, DI oraz Jcc i Ccc.
- Zmiana **zachowania we wspólnej ścieżce** (dodatkowy cykl, kolejność dostępów, warunek przerwania): metoda wirtualna wołana z tej ścieżki.
- Gdy pomiar wskaże inaczej, rozstrzyga pomiar, a decyzja dostaje marker `// perf-reviewed YYYY-MM-DD: ...`.

**Pomiar** (`DispatchStrategyBenchmarkTests`, Trait `Performance`): to samo zachowanie, czyli 9 dodatkowych stanów T zajętego warunkowego CALL (CNC), zrealizowane na dwa sposoby. A: osobny handler we wpisie tabeli. B: wspólny handler wołający `protected virtual int TakenCallExtraCycles()`, nadpisaną w klasie `sealed`. Program: 16 × `CNC` w pętli `JMP`, 1 mln kroków, Release, najlepszy z 5 próbek (kolejność A i B na przemian), asercja 0 B.

| Wariant | ms na 1 mln instrukcji | Alokacje |
|---|---|---|
| A: wpis w tabeli | ok. 7,1 (zakres 7,1-8,6; 13,2 przy obciążonej maszynie) | 0 B |
| B: metoda wirtualna | ok. 7,2 (zakres 7,1-8,9; 12,4 przy obciążonej maszynie) | 0 B |

Stosunek B/A w 8 uruchomieniach: 0,94-1,13, typowo 1,00-1,06 (granica szumu ok. ±10%). Pomiar nie obala reguły.

Zastrzeżenia, które należą do reguły:

- Zmierzono tylko przypadek **jednotypowy**: JIT (dynamiczny PGO) widzi jeden typ odbiorcy i odwirtualnia wywołanie. Przypadek naprawdę polimorficzny (kilka nadpisań w jednym procesie, wywołanie nie odwirtualnione) nie jest zmierzony; jego koszt to zwykłe wywołanie pośrednie.
- Propozycja uzupełnienia reguły (nie wprowadzona do projektu): dla zachowań w najgorętszej ścieżce (każdy krok) preferuj wpis w tabeli, bo nie zależy od PGO; dla zachowań rzadkich lub w obrębie jednej instrukcji metoda wirtualna jest równie tania.
- Pułapka pomiarowa: gdy produkcyjny `Intel8085Cpu` przeszedł przez wspólny `Step` **przed** pomiarem, wariant B wychodził 2,2-2,8 × wolniejszy (6 z 8 uruchomień pierwotnej wersji testu), a przy krótszej rozgrzewce zdarzały się próbki ok. 25 ms dla obu wariantów (kod tier-0). Przyczyna (profil PGO i tiering wspólnego `Step` zależny od przebytych typów) nie została ustalona. Wnioski: wyniki mikrobenchmarków wariantów zależą od historii JIT w procesie, a test rozgrzewa dokładnie mierzone typy (2 serie po 20 par z przerwą 300 ms) i uruchamia produkcyjny rdzeń dopiero po pomiarze.

## Pilot: Intel 8080 i Intel 8085

- **`Intel8080Cpu`** (`public partial class`, `CpuBase<Intel8080Cpu, Intel8080Config>`): pełna lista 256 opkodów 8080 z aliasami nieudokumentowanymi (NOP 08h-38h, JMP CBh, CALL DDh/EDh/FDh, RET D9h), flagami i cyklami zgodnymi bit w bit z `Cpu8080`, EI z opóźnieniem o jedną instrukcję, `RaiseInterrupt(opkod, operandy)` i obsługą przerwania przez `TryServiceInterrupt`. Rejestry w strukturze, flagi S/Z/P z tablicy; tabela cykli pochodzi z projektu na licencji MIT (atrybucja w `LICENSE.txt` projektu `Cpu.I8085`).
- **`Intel8085Cpu`** (`sealed`, dziedziczy po `Intel8080Cpu`): wariant bez kopiowania ciała 8080. Dodaje:
  - RIM (20h) i SIM (30h) jako wpisy tabeli, linie SID i SOD, maski RST 7.5/6.5/5.5;
  - przerwania TRAP (wektor 24h, niemaskowalne, zbocze i poziom), RST 7.5 (zbocze, zatrzask), RST 6.5 i 5.5 (poziom), INTR jak w 8080; priorytet TRAP > 7.5 > 6.5 > 5.5 > INTR; obsługa TRAP i RST x.5 trwa 12 stanów T, jak RST;
  - `Intel8085Config`: tablica cykli 8085 różni się od 8080 dla 121 opkodów (MOV r,r' 4, HLT 5, INR/DCR r 4, INX/DCX 6, PUSH 12, RST 12, CALL 18, Rcc 6/12, Jcc 7/10, Ccc 9/18, XTHL 16, PCHL i SPHL 6, DSUB/ARHL/RDEL/LDHI/LDSI/SHLX/LHLX 10, RSTV 6, JNK/JK 7/10); Jcc i Ccc mają własne handlery, Rcc działa przez samą tablicę;
  - nieudokumentowane opkody 8085 (`Intel8085Undocumented.cs`): DSUB (08h), ARHL (10h), RDEL (18h), LDHI (28h), LDSI (38h), RSTV (CBh), SHLX (D9h), LHLX (EDh), JNK (DDh), JK (FDh); flagi V (bit 1) i K (bit 5) w układzie 8080 (bity 1 i 5, stałe na 8080); semantyka wg MAME `i8085.cpp` i badań układów rzeczywistych, zastrzeżenia w nagłówku pliku;
  - stan przerwań w migawce przez `CaptureExtra`/`RestoreExtra` (odrzuca ustawione bity zarezerwowane) i `OnRestored`, które przelicza bramkę żądań.
  Źródło: Intel MCS-85 User's Manual (RIM/SIM, przerwania, tabela stanów T).

Dowód poprawności i wydajności (testy w `tests/Emulation/WpfApp4.Emu.Cpu.I8085.Tests`):

| Kontrola | Wynik |
|---|---|
| Test różnicowy 8080 z `Cpu8080` bez przerwań | 200 ziaren × 2000 instrukcji; po każdym kroku rejestry, flagi, `TotalCycles`, wynik `Step`, na końcu cała pamięć i ruch na portach: zgodne |
| Test różnicowy z przerwaniami, HLT, EI i DI | 200 ziaren × 2000 instrukcji, losowe `SetIrq` i `RaiseInterrupt` (RST i dowolny opkod z 0-3 operandami); wymagane >300 obsłużonych przerwań i >30 wybudzeń z HLT, w praktyce ok. 540 i 57: zgodne |
| Test różnicowy 8085 z `Intel8080Cpu` | 100 ziaren × 1500 kroków, cykle porównywane dla opkodów o równych cyklach: zgodne |
| `cpudiag.bin` na `Intel8080Cpu` | wypisuje `CPU IS OPERATIONAL` (648 kroków, 4894 cykli) |
| `zexdoc.com` na obu rdzeniach | identyczne wyjście, kroki, cykle, rejestry i pamięć; patrz ograniczenia (słaby dowód) |
| Bramka wydajności `Intel8080Cpu` / `Cpu8080` (Release, najlepszy z 5, 1 mln kroków, próg 1,5) | pętla `JMP 0000h`: 0,41-0,71; program mieszany: 0,32-0,47; 0 B. Jeden wcześniejszy przebieg przy obciążonej maszynie dał 1,07 (przed zmianą kolejności rdzeni w próbkach). W Debug: 0,88 i 0,71 |
| Testy w projektach (uruchomione 2026-12-12, Debug) | `Cpu.Framework.Tests` 25/25, `Cpu.I8085.Tests` 145/145 (programy referencyjne uruchamiane, gdy pliki są dostępne) |

Wartości bezwzględne czasów są zaszumione przy równoległych budowach; wiarygodny jest stosunek w jednym procesie. Markery `perf-reviewed` z pełnymi liczbami są w `CpuBase.Step`, `Intel8080Cpu`, `Intel8085Cpu`, `Intel8085Cpu.Gate` i `DispatchStrategyBenchmarkTests`. Bramka żądań w `Intel8085Cpu.Gate` (2026-12-12): wcześniejszy `NmiPending = _int.Requests` wywoływał `TryServiceInterrupt` w każdym kroku nawet przy zamaskowanym RST 6.5/5.5 trzymanym wysoko (42,3 ms na 1 mln kroków pętli JMP); teraz `NmiPending` obejmuje tylko żądania możliwe do obsłużenia (TRAP, impuls, RST x.5 nieprzesłonięte maską lub EI) i jest przeliczane przy każdej zmianie stanu (linie, SIM, EI/DI, obsługa przerwania, reset, restore): 20,4 ms, ścieżka bez żądań 20,5 ms, 0 B.

## Ograniczenia

- **Nieudokumentowane opkody 8085** są zaimplementowane (patrz wyżej), ale semantyka flag LDHI/LDSI (brak zmian flag) pochodzi z MAME, a bit V po RDEL (nowy bit 15 ≠ CY) nie został potwierdzony na układzie rzeczywistym; oba są opisane w nagłówku `Intel8085Undocumented.cs`. Flagi X5 (K) i V używają bitów 5 i 1, stałych na 8080.
- **Prefiksy opkodów nie są obsługiwane.** Tabela ma do 256 wpisów (opkod jednobajtowy); mechanizm prefiksów (CB, ED itd.) trzeba dodać w zadaniu, które go potrzebuje.
- **RIM i bit 3 po TRAP oraz po EI nie są potwierdzone tekstem manuala.** Zaimplementowano wg specyfikacji projektu: po TRAP bit 3 pokazuje IE sprzed TRAP (do pierwszego EI, DI lub innego przerwania), a RIM tuż po EI czyta IE=0 przez opóźnienie o jedną instrukcję. MCS-85 mówi tylko, że bit 3 pokazuje przerzutnik IE i że TRAP jest niemaskowalny. Zachowanie przypięte testami; do weryfikacji z manualem.
- **`zexdoc.com` to ćwiczenie Z80**, więc test różnicowy z nim jest słaby: na 8080 program kończy się po 7539 krokach i wypisuje tylko baner. Poprawność ALU opiera się na `cpudiag` i testach różnicowych z losowymi programami. Prawdziwego ćwiczenia 8080 (8080EXER) nie ma w używanym katalogu.
- **Programy referencyjne leżą poza repozytorium** (`cpudiag.bin`, `zexdoc.com`; katalog ze zmiennej środowiskowej `CPUREF_DIR`, domyślnie `E:\emulators\cpu-vibe-008\data`); nie kopiuj ich do repo. Gdy brak plików, oba testy są pomijane (xUnit `Skip`), a nie zaliczane po cichu.
- **Znane odziedziczone odstępstwo od układu Intela.** `Cpu8080` (a więc `Intel8080Cpu`, odtworzony bit w bit i przypięty testem `DiRightAfterEi_ShouldLeaveInterruptsEnabled_LikeCpu8080`) pozostawia przerwania włączone, gdy `EI` jest bezpośrednio przed `DI`; prawdziwy 8080 tak się nie zachowuje. Poprawka wymaga zmiany obu rdzeni i testu; decyzja użytkownika czeka.
- **`RaiseNmi()` na 8080** w `Intel8080Cpu` ustawia flagę, którą rdzeń zeruje przy najbliższym kroku (8080 nie ma NMI; jak w `Cpu8080`, gdzie metoda nic nie robi). Na 8085 to impuls TRAP.
- **Migawka nie jest zgodna z `Cpu8080`**: ma format bazy (binarny), nie JSON; migawki 8085 nie są nigdzie zapisywane.
- **Test dispatchu mierzy tylko przypadek jednotypowy** (zob. wyżej); koszt wywołania polimorficznego nie jest znany.
- **`InternalsVisibleTo`** dla projektu testów w `WpfApp4.Emu.Cpu.I8085.csproj` służy wyłącznie `DispatchStrategyBenchmarkTests` (handlery testowe sięgają do `FetchWord`, `Push`, `Condition`); zmienia tylko metadane zestawu.
- **Weryfikacja całego rozwiązania** wykonana 2026-12-12: `dotnet build WpfApp4.slnx` (0 ostrzeżeń, 0 błędów), `dotnet test WpfApp4.slnx` — wszystkie projekty poza jednym testem wydajnościowym Amigi (`PaulaSerialIdleMachineRunHasNoMaterialOverheadOrAllocations`, szum pomiarowy przy równoległym przebiegu, w izolacji przechodzi); projekty zmiany (`Cpu.I8085.Tests` 145/145, `Cpu.Framework.Tests` 25/25, `Machines.Cpm.Tests`, `WpfApp4.Tests` z kontrolą checklisty) zielone.

## MCP

Rdzeń 8085 jest osiągalny z poziomu MCP jako profil `cpm-8085` maszyny CP/M (wybór przez `select_profile`; baner wypisuje nazwę rdzenia, debugger pokazuje rejestry przez standardowe kontrakty runtime). Mechanizm pozostaje biblioteką rdzeni bez modułu UI. Pokrycie MCP maszyn opisuje [macierz MCP](../mcp-coverage.md).

## Powiązane materiały

- [Projekt mechanizmu](specs/2026-12-11-custom-cpu-framework-design.md) i [plan wdrożenia](plans/2026-12-11-custom-cpu-framework-plan.md)
- [Architektura](../architecture.md): warstwa `Emu.Cpu.Framework`
- [Roadmapa maszyn](machines-roadmap.md)
- [Indeks procesorów](chips/processors/README.md) i [checklista układów](chips/checklist.md)
- [Cpu6502Variant i CpuVariant](../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/CycleExact/CpuVariant.cs): wcześniejszy mechanizm wariantu w 6502
