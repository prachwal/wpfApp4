# Wstępna analiza przed implementacją Intel 80486

**Status:** analiza planu, bez zmian w kodzie.  
**Zakres:** `docs/emulation/cpu-80486-plan.md` oraz aktualny podział CPU `Cpu80386`.

## Cel i kryterium gotowości

Ta analiza ma wskazać decyzje, które należy zamknąć przed rozpoczęciem implementacji 80486. Plan obejmuje nie tylko instrukcje CPU, ale też wyjątki, FPU, wydajność, nową płytę PC, konfigurator i dokumentację. Jego zakres jest więc większy niż „dodać kilka opkodów”.

Implementację można rozpocząć po tym, jak:

1. określimy dokładnie, które warianty procesora emulujemy i które z nich mają CPUID;
2. ustalimy kontrakt atomowości `LOCK` w obecnej magistrali;
3. rozdzielimy zachowanie wymagane przez specyfikację od uproszczeń emulatora i przypadków niezdefiniowanych;
4. potwierdzimy model wyjątków oraz reguły aktualizacji EFLAGS dla poziomów uprzywilejowania;
5. podzielimy pracę na etap CPU i osobny etap integracji płyty/UI.

## Ustalenia z przeglądu kodu

- CPU jest obecnie implementowany jako `public sealed partial class Cpu80386`; jego pliki częściowe obejmują m.in. dekodowanie, wykonanie, stronicowanie, wyjątki, zadania, migawki i cykle.
- `Cpu80386State.EFLAGS` obecnie stosuje stałą maskę `0x00037FD5u`. Dodatkowe stałe maskujące EFLAGS występują w ścieżkach `IRET` i `POPFD`/`POPF`.
- `WriteCr0` i obsługa `0F 01` znajdują się w istniejących plikach `Cpu80386.Extended.cs` i `Cpu80386.Descriptors.cs`; TLB jest w `Cpu80386.Paging.cs`.
- `CheckedAddress` i `TryCheckedAddress` są wspólnymi punktami weryfikacji adresów operandów. Włączenie `#AC` tam wymaga rozróżnienia zwykłych operandów od dostępu do deskryptorów, tablic stronicowania i adresów systemowych.
- Obsługa FPU jest rozdzielona pomiędzy CPU i magistralę PC. Plan słusznie wymaga prześledzenia całej ścieżki IRQ13/#MF, zanim zmieni jej właściciela.

Te punkty potwierdzają, że zmiana musi być modelowana jako rozszerzenie z zachowaniem 386, a nie tylko jako nowy zestaw instrukcji.

## Inwentaryzacja bieżącego kodu

Poniższe obserwacje pochodzą z przeglądu repozytorium i opisują stan obecny; nie są propozycją implementacji.

| Obszar | Stan obecny | Konsekwencja dla planu |
|---|---|---|
| Rdzeń i publiczny kontrakt | `src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.cs:10-53`: jedna klasa `sealed partial`, konstruktor przyjmuje magistralę i porty, `Name` zwraca stałe `Intel 80386`. Komentarz klasy nadal określa ją jako rdzeń 386 w trybie rzeczywistym, z osobno rozwijanymi funkcjami trybu chronionego. | Wariant CPU dotyka kontraktu debugowania/nazwy oraz komentarzy i testów, nie tylko konstruktora. Zmiana nazwy powinna zachować oczekiwania testów i mapowania istniejącego UI.
| Rejestry debuggera | `Cpu80386.cs:12-23, 78-95, 98-134`: katalog, odczyt i zapis rejestrów są trzema osobnymi listami/mapowaniami. Dostępne TR to obecnie tylko `TR6` i `TR7`. | Dodanie TR3–TR5 wymaga aktualizacji wszystkich trzech miejsc; samo dopisanie stanu nie ujawni ich debuggerowi ani MCP.
| Reset | `Cpu80386.cs:137-150` wywołuje `State.Reset()`, a następnie ustawia ET tylko wtedy, gdy podpięty jest `Fpu80387`. `Cpu80386State.cs:89-110` ustawia `EDX=0x0300`, `CR0=0` oraz zeruje rejestry TR6/TR7. | Model procesora musi wpływać na reset CPU i stan. Należy zachować bieżące zachowanie 386, także kolejność podłączania FPU i resetu maszyny.
| EFLAGS | `Cpu80386State.cs:43-47` stosuje maskę `0x00037FD5`. `Execution.cs` ma osobną maskę w POPF (około linii 497–503), a `Interrupts.cs:370,441-443` ma osobne 32-bitowe maski dla IRET/V86 i dodatkowe reguły CPL/IOPL. | Zmiana wyłącznie settera stanu nie wystarczy. Zachowane reguły uprawnień trzeba zintegrować z maską funkcji procesora; IRET zawiera już logikę warunkową zależną od CPL.
| Obsługa wyjątków | `Cpu80386.Interrupts.cs:342` już klasyfikuje wektor 17 jako wyjątek z kodem błędu (`HasErrorCode` obejmuje `8,10,11,12,13,14,17`). | Punkt planu o dodaniu `#AC` do listy kodów błędu jest już spełniony w tej części kodu. Pozostaje sprawdzić, czy nowe źródło wyjątku poprawnie dostarcza kod 0 i czy ścieżka dostarczenia zachowuje go na stosie.
| CR0 i instrukcje rozszerzone | `Cpu80386.Extended.cs:8-16` maskuje CR0 do `0x8000000F` i zachowuje poprzednie ET. `ExecuteExtended` obsługuje CR/DR/TR z uprawnieniami CPL0; TR dopuszcza tylko indeksy 6/7. | Plan musi rozszerzyć walidację CR0 warunkowo według modelu, a nie wymienić bezwarunkowo maskę. Sprawdzenie uprawnień MOV CR/DR/TR już istnieje i powinno zostać zachowane.
| Dekodowanie `LOCK` | `Cpu80386.Execution.cs:103-104,161` sprawdza prefiks przed wykonaniem instrukcji; `IsLockableMemoryOperation` jest metodą statyczną opartą o opcode/ModR/M. Dekoder przechowuje `LockPrefix` w `Cpu80386.Decoder.cs`. | By rozróżnić instrukcje dozwolone tylko dla 486, walidacja LOCK będzie potrzebować dostępu do modelu albo osobnej walidacji po dekodowaniu. Aktualny warunek odrzuca niedozwolony prefiks, ale nie zapewnia sam z siebie blokady magistrali.
| Stronicowanie/TLB | `Cpu80386.Paging.cs:6-61` używa 4096-wpisowego, bezpośrednio mapowanego TLB. Kontrola prawa zapisu obecnie sprawdza `user && write`; supervisor może pisać do strony read-only. `CR3` maskuje katalog do `0xFFFFF000`. `FlushTlb` w `Cpu80386.cs:245-252` zwiększa generację. | `CR0.WP` wymaga zmiany zarówno TLB-hit, jak i page-walk. Pojedyncze INVLPG może unieważnić tylko slot odpowiadający stronie, ale należy zachować semantykę generacji. PWT/PCD CR3 nie powinny zmieniać maski adresu katalogu.
| Adresy operandów i `#AC` | `Cpu80386.Operands.cs:114-168` najpierw sprawdza segment i limit w `CheckedAddress`/`TryCheckedAddress`; tłumaczenie liniowe następuje dalej przez `LinearBus`. Dostęp FPU w `Coprocessor.cs:32-40` przechodzi przez `CheckedAddress(..., 8)`. | `#AC` można dodać w centralnym miejscu zwykłych operandów, ale trzeba ocenić wszystkie wywołania tego helpera: nie każdy dostęp 48-bitowy ani systemowy odpowiada zwykłemu dostępowi danych. Dla FPU bieżący interfejs adresu nie przekazuje rozmiaru rzeczywistego operandu (zawsze waliduje zakres 8), więc nie pozwala bezpośrednio spełnić proponowanej macierzy wyrównań.
| FPU i IRQ13 | `Cpu80386.Coprocessor.cs:8-16,42-50` przechowuje koprocesor, przy podłączeniu ustawia ET według typu `Fpu80387`, a ESC zgłasza `#NM` przy EM/TS. `AtBus.cs:241-244` subskrybuje `UnmaskedErrorRaised` i zawsze zgłasza IRQ13. | `CR0.NE` wymaga zmiany koordynowanej między CPU i AT bus. Trzeba też sprawdzić semantykę odpinania subskrypcji przy wymianie FPU; obecna metoda CPU tylko nadpisuje pole.
| Migawki | `Cpu80386.Snapshot.cs:12-39` serializuje `Cpu80386State` oraz cykle, przerwanie, cień przerwania i kontynuację REP; przy odtworzeniu przywraca stan i opróżnia TLB. Migawka nie zapisuje osobnego modelu CPU. | Jeśli model zostanie własnością instancji, migawka powinna walidować zgodność wariantu albo jednoznacznie go odtwarzać. Nowe pola stanu można dodać do zserializowanego `Cpu80386State`, lecz zgodność starszych zapisów wymaga testu.
| Integracja PC | `Pc386Machine.cs:28-60` akceptuje wyłącznie CPU `80386`, tworzy `Cpu80386` bez modelu, ustawia CMOS coprocessor z `hardware.Coprocessor` i opcjonalnie tworzy FPU. Sesja PC rozpoznaje 386 przez `PcEmulatorSession.cs:174-186`; profil przekazywany do maszyny jest upraszczany w `:1065`. | Integracja 486 wymaga propagacji identyfikatora CPU przez konfigurację, mapper, `MachineProfile` i fabrykę maszyny. Zmiana tylko walidacji `Pc386Machine.Create` nie wystarczy.
| Mapper i katalog PC | `PcHardwareMapper.cs:67-95` opisuje mapowanie wariantu 80386 i ma ramię `"80386"`; `PcModuleConfigurations.cs:31-69` składa katalog z list płyt XT/AT/PS2/PC386 i tworzy profil `pc386-vga`. `PcHardwareMapper.cs:372,381` ma też jawne warunki dla CPU 80286/80386. | Nowa płyta wymaga aktualizacji nie tylko listy płyt, ale także mapowania procesora, funkcji wyliczających luki i warunków kart zależnych od CPU. Profil startowy jest budowany w kodzie na podstawie presetu 386.
| Zestaw testów i benchmark | Projekt `tests/Emulation/WpfApp4.Emu.Cpu.I80386.Tests` ma oddzielne testy dekodera, instrukcji, wyjątków, przerwań, stronicowania, segmentów, zadań, migawek i akceptacji FPU/trybu chronionego. `Cpu80386PerformanceTests.cs` wykonuje 4 mln kroków w pięciu przebiegach, raportuje najlepszy wynik i asercję 0 B alokacji. Test migawki porównuje serializowany stan i wymaga zgodności nazwy CPU/wersji formatu. | Można rozszerzyć istniejący wzorzec testów, ale planowany pomiar bazowy powinien użyć dokładnie istniejącego benchmarku i tych samych warunków. Ten przegląd kodu nie uruchamiał benchmarku, więc nie ustala wartości bazowej. Testy migawki muszą uwzględnić obecną walidację nazwy CPU oraz zgodność wersji formatu.

### Rzeczy już obecne, których nie należy implementować ponownie

- Wektor `#AC` 17 jest już uwzględniony w `HasErrorCode`.
- TLB jest opróżniany po zapisie CR3 i CR0; wprowadzenie `INVLPG` powinno dodać invalidację strony bez zastępowania tej ścieżki.
- Wykonanie `WAIT` ma już osobną kontrolę EM/TS w `Cpu80386.Execution.cs` (przypadek `0x9B`); obsługa błędu natywnego powinna zostać włączona do tej istniejącej ścieżki.
- Rzeczywiste i chronione ścieżki EFLAGS już mają różne reguły. Należy je rozszerzyć, a nie zastąpić jednym globalnym maskowaniem.
- `IsLockableMemoryOperation` dopuszcza obecnie instrukcje RMW 386 i operacje bitowe `0F AB/B3/BB/BA`; metoda jest statyczna. Nowe dozwolenia 486 wymagają model-aware walidacji, ale synchronizacja pamięci nadal jest osobnym zagadnieniem.

### Punkty wymagające dalszego przeglądu kodu

- Pełna lista wywołań `CheckedAddress`/`TryCheckedAddress` i to, które z nich są zwykłymi dostępami danych dla celów `#AC`.
- Obsługa przerwania błędu FPU w `Fpu8087` i szczegóły `AtBus.AttachCoprocessor`, w tym cykl życia subskrypcji zdarzenia.
- Definicja `IsLockableMemoryOperation` i możliwości synchronizacji magistrali w `IBus`/`IWideBus` oraz `AtBus`.
- Testy PC, katalogi płyt i zasady tworzenia profili, aby określić wszystkie wymagane punkty integracji 486.

## Decyzje wymagane przed kodowaniem

### 1. Tożsamość i zakres wariantów

`I80486DX2` nie określa jednoznacznie obsługi `CPUID`: instrukcja pojawiła się w późniejszych wariantach 486, a nie we wszystkich układach DX2. Obecna nazwa modelu sugeruje, że każdy DX2 ma tę funkcję. Należy albo nazwać wariant precyzyjnie (np. uwzględnić rodzinę/stepping, który emulujemy), albo modelować możliwość CPUID osobno od nazwy DX2.

Analogicznie sygnatura identyfikacyjna i wartości resetowe EDX powinny być przypisane do jawnie wybranego modelu/steppingu. Nie należy zakładać, że jedna wartość reprezentuje wszystkie układy oznaczone 80486SX, DX lub DX2.

**Proponowana decyzja:** ograniczyć deklarowaną zgodność do konkretnych, nazwanych wariantów i tabeli cech. Domyślne `Cpu80386(bus, ports)` nadal tworzy 386.

### 2. Atomowość `LOCK`

Plan dopuszcza `LOCK XADD` i `LOCK CMPXCHG`, ale nie wskazuje mechanizmu, który atomowo obejmuje odczyt i zapis pamięci. Samo sprawdzenie, czy operand jest pamięcią, oraz sekwencja `ReadLinear`/`WriteLinear` nie zapewniają atomowości. Trzeba ustalić, czy magistrala ma istniejący kontrakt blokady; jeśli go nie ma, zakres gwarancji emulatora musi zostać jawnie ograniczony albo kontrakt dodany przed tymi instrukcjami.

**Warunek wejścia w implementację:** wskazać konkretny interfejs/obszar kodu zapewniający blokadę i test, który może wykryć przeplot, albo udokumentować, że emulator nie modeluje współbieżnych agentów magistrali i nie deklarować pełnej atomowości.

### 3. Niezdefiniowane zachowanie `BSWAP` z rozmiarem 16-bitowym

Instrukcja `BSWAP` jest zdefiniowana dla rejestru 32-bitowego. Plan podaje określony wynik dla prefiksu rozmiaru operandu 16-bit, jednocześnie opisując go jako niezdefiniowany przez specyfikację. Taki wynik nie powinien być wymaganiem zgodności ani kryterium testu.

**Proponowana decyzja:** testować zdefiniowaną postać 32-bitową; dla 16-bitowej postaci wybrać i opisać politykę emulatora jako zachowanie poza gwarancją sprzętową.

### 4. EFLAGS i uprawnienia

Zastąpienie stałych masek wspólną maską modelu jest potrzebne, ale samo nie definiuje reguł `POPFD`/`IRETD`. Aktualizowane flagi zależą również od trybu pracy i CPL. Plan sygnalizuje ryzyko dotyczące `VM` i `RF`, lecz nie podaje pełnej macierzy zachowania.

**Warunek wejścia w implementację:** opisać dla 386 i 486, dla trybu rzeczywistego, chronionego i V86, które bity są zapisywalne przez `POPF[D]` i `IRET[D]`, a które są zachowywane lub ignorowane. Testy detekcji AC/ID powinny używać ścieżki instrukcji, a nie tylko bezpośredniego settera stanu.

### 5. Reset i źródło prawdy dla modelu

Plan proponuje model w `Cpu80386` i jednocześnie `Reset(Cpu80386Model model)` w stanie. Można w ten sposób zresetować stan do innego modelu niż ten, który dekoder i logika CPU używają.

**Proponowana decyzja:** `Cpu80386.Model` jest niezmienny; reset stanu przyjmuje cechy wyliczone z tego modelu albo CPU inicjalizuje stan przez jedną metodę. Nie udostępniać resetu pozwalającego zmienić model instancji.

### 6. Dokładność cykli i cache

Tabela cykli opisana w planie podaje konkretne wartości, ale emulator nie ma modelować cache L1. Koszt rzeczywistego dostępu zależy od operandów i warunków magistrali, więc liczby trzeba określić jako uproszczone czasy bazowe, a nie pełną zgodność czasową. Przed zmianami w gorącej pętli wymagane są pomiary 386 i 486 tą samą metodą.

**Proponowana decyzja:** w pierwszym etapie utrzymać prosty, jawnie ograniczony model cykli; nie rozbudowywać cache ani magistrali lokalnej w ramach tej pracy.

### 7. FPU: 487SX i błędy natywne

487SX jest elementem konfiguracji platformy 486SX, a nie tylko zamienną nazwą standardowego koprocesora. Przed automatycznym podpięciem FPU należy potwierdzić, jak model maszyny reprezentuje obecnie koprocesor, sygnał IRQ13, CMOS i reset CPU. W szczególności jedna ścieżka błędu nie może jednocześnie zgłosić IRQ13 i oczekującego `#MF`.

**Warunek wejścia w implementację:** rozpisać zachowanie dla 386 + FPU, 486SX bez FPU, 486SX + 487SX, 486DX z wbudowanym FPU oraz trybów `CR0.NE=0/1`; przypisać każdemu przypadkowi oczekiwany wyjątek/przerwanie i moment jego zgłoszenia.

## Sugestia podziału pracy

1. **Rozpoznanie i decyzje:** potwierdzić modele, źródła specyfikacji, semantykę flag, atomowość magistrali i FPU. Nie dodawać jeszcze płyty ani UI.
2. **Rdzeń CPU:** model, reset, rejestry, CR0/CR3, instrukcje 486, TLB, `#AC`, migawki. Zachować ścieżkę 386 i mierzyć jej wydajność przed/po.
3. **Testy CPU:** instrukcje, wyjątki, uprzywilejowanie, stronicowanie, flagi, migawki i alokacje. Dopiero po przejściu tego etapu uznać rdzeń za gotowy.
4. **Integracja platformy:** FPU, profile/płyta 486, mapper, konfigurator i lokalizacja.
5. **Dokumentacja i runtime:** checklisty emulacji, roadmapa, architektura, build/testy oraz weryfikacja działającej aplikacji przez MCP.

Taki podział ogranicza ryzyko równoczesnego debugowania błędów CPU, BIOS-u, konfiguracji płyty i UI.

## Źródła techniczne do weryfikacji

- [Intel 80486 Microprocessor Programmer’s Reference Manual (1990)](https://bitsavers.trailing-edge.com/components/intel/80486/240440-002_i486_Microprocessor_Nov89.pdf) — instrukcje 486, rejestry, flagi, stronicowanie i zachowanie procesora.
- [Intel 486 Programmers Reference Manual (1992)](https://bitsavers.trailing-edge.com/components/intel/80486/1992_Intel_486_Programmers_Reference_Manual.pdf) — opis `CMPXCHG` oraz późniejszych cech wariantów 486.
- [Intel manual: CPUID and processor identification notes](https://phone.manualsonline.com/manuals/mfg/intel/253668032us.html?p=766) — wskazanie ograniczonej dostępności CPUID w późniejszych modelach 486.

Źródła te należy sprawdzić wprost dla każdej wartości rejestru, wyjątku i czasu cyklu przed wpisaniem jej jako kryterium akceptacji. W szczególności nie traktować zachowań niezdefiniowanych ani uproszczeń emulatora jako wymagań sprzętowych.

## Wniosek

Plan jest dobrym katalogiem zakresu, ale wymaga krótkiego etapu decyzji przed implementacją. Najważniejsze blokery to zakres wariantów CPUID, gwarancja atomowości `LOCK`, reguły `POPFD`/`IRETD` oraz spójny model resetu. Po ich rozstrzygnięciu można rozpocząć od rdzenia CPU i testów, pozostawiając płytę oraz UI na osobny etap.
