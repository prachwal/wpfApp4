# Issue #49: baseline wydajności 80386/80486

## Cel i stan

Zapisuje wyniki prac z EPIC #49. Stan: **w trakcie**. Pomiary wykonano 30.12.2026 na Intel Core i5-10400F @ 2.90 GHz, 12 logicznych procesorach, .NET SDK 10.0.405 / runtime 10.0.16. Host odpowiada rodzinie docelowej i5-10400, ale dokładny wariant to 10400F.

## T01 — benchmark CPU-only

`Cpu80486PerformanceTests.StepBatch_CpuOnlyWorkload_ShouldReportBestOfFive` uruchamia te same 2 mln emulowanych cykli po pięciu próbach rozgrzewających i pięciu pomiarowych, na świeżym CPU i magistrali `IDirectRamBus` dla każdej próby. Raportuje czas, M cykli/s, M instrukcji/s i minimalne alokacje z pięciu pomiarów. Liczba instrukcji jest wyliczana z akumulatora i końcowego EIP dla deterministycznego workloadu. RAM32 real używa prefiksu `66` dla odczytu, INC i zapisu dword; pętla V86 pozostaje osobnym workloadem.

Polecenie pomiarowe:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
dotnet test tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests/WpfApp4.Emu.Cpu.I80486.Tests.csproj -c Release --no-restore -m:1 -nr:false --nologo -v quiet --filter FullyQualifiedName~StepBatch_CpuOnlyWorkload_ShouldReportBestOfFive --logger 'console;verbosity=detailed'
```

Runtime .NET 10.0.16, SDK 10.0.405. CPU-only wyniki:

| Obciążenie | Best / mediana | M cykli/s best / med | M instr./s best / med | Min. alokacje |
|---|---:|---:|---:|---:|
| rejestry, INC/JNZ | 29,0 / 38,5 ms | 69,03 / 51,92 | 3,98 / 2,99 | 808 B |
| RAM32 real mode | 31,6 / 33,4 ms | 63,38 / 59,93 | 63,38 / 59,93 | 40 B |
| V86 z pagingiem | 47,2 / 80,0 ms | 42,34 / 24,99 | 4,37 / 2,58 | 40 B |
| protected 32-bit flat | 20,8 / 22,6 ms | 95,99 / 88,50 | 47,99 / 44,30 | 40 B |

Rozrzut pozostaje duży: np. RAM32 real w pięciu pomiarach zajęło 31,6–34,9 ms, a V86 47,2–87,3 ms. Okazjonalne alokacje 8 KB w pojedynczych pomiarach nie wystąpiły w najlepszym przebiegu; to ślad aktywności runnera/GC. Tabela jest punktem odniesienia, nie dowodem zysku względem wcześniejszej wersji ani akceptacją optymalizacji. Podane pętle nie są równoważne 20 mln cykli z historycznego pomiaru w #49.

Dodano dopasowany benchmark referencyjny `Step_And_StepBatch_SameWorkload_ShouldReportBestOfFive`: dla każdego workloadu uruchamia `Step()` i `StepBatch()` na świeżym CPU, tej samej magistrali, stanie początkowym i budżecie 2 mln cykli. Oba warianty mają pięć prób rozgrzewających i pięć mierzonych. Test sprawdza końcowy EIP, EAX, pełny dword pod adresem zapisu oraz liczbę cykli. Release:

| Obciążenie | `Step()` best / med. ms | `Step()` M cykli/s best / med. | `Step()` M instr./s best / med. | `StepBatch()` best / med. ms | `StepBatch()` M cykli/s best / med. | `StepBatch()` M instr./s best / med. | Mediana przyspieszenia | Min. alokacje Step / Batch |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| rejestry, INC/JNZ | 39,8 / 41,3 | 50,25 / 48,40 | 2,89 / 2,79 | 20,6 / 21,5 | 97,32 / 93,05 | 5,61 / 5,36 | 1,92x | 864 / 8 656 B |
| RAM32 real mode | 88,7 / 88,9 | 22,56 / 22,49 | 22,56 / 22,49 | 30,8 / 31,8 | 64,91 / 62,82 | 64,91 / 62,82 | 2,79x | 7 888 / 7 888 B |
| V86 z pagingiem | 91,0 / 94,3 | 21,99 / 21,21 | 2,27 / 2,19 | 39,9 / 41,3 | 50,07 / 48,46 | 5,16 / 5,00 | 2,28x | 7 888 / 136 B |
| protected 32-bit flat | 33,1 / 34,3 | 60,44 / 58,22 | 30,22 / 29,11 | 15,1 / 15,3 | 132,61 / 130,97 | 66,30 / 65,48 | 2,25x | 7 888 / 7 888 B |

Mimo pięciu rozgrzewek rozrzut nadal jest duży w części workloadów; np. CPU-only V86 w tym przebiegu miało zakres 47–87 ms. `StepBatch` był szybszy medianowo 1,92–2,79x w tym przebiegu. To porównanie referencyjnego `Step()` z aktualnym `StepBatch()`, nie porównanie z wcześniejszą wersją CPU ani pomiar pełnej aplikacji. Polecenie: `dotnet test tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests/WpfApp4.Emu.Cpu.I80486.Tests.csproj -c Release --no-restore -m:1 -nr:false --nologo -v quiet --filter 'FullyQualifiedName~Step_And_StepBatch_SameWorkload_ShouldReportBestOfFive' --logger 'console;verbosity=detailed'`.

Dwa kolejne pełne przebiegi tego samego testu Release (każdy 5 warm-up + 5 próbek, bez zmian kodu pomiarowego) potwierdziły przewagę `StepBatch`, ale nie usunęły różnic między uruchomieniami:

| Obciążenie | Mediana `StepBatch()` ms — przebieg A / B | Mediana M cykli/s — A / B | Mediana przyspieszenia — A / B |
|---|---:|---:|---:|
| rejestry, INC/JNZ | 23,8 / 21,9 | 84,21 / 91,50 | 2,01x / 1,89x |
| RAM32 real mode | 32,7 / 32,3 | 61,14 / 61,87 | 2,75x / 2,87x |
| V86 z pagingiem | 45,8 / 46,1 | 43,71 / 43,35 | 2,13x / 2,18x |
| protected 32-bit flat | 19,1 / 16,9 | 104,59 / 118,08 | 1,98x / 2,00x |

Są to powtórzenia porównania dwóch aktualnych ścieżek, nie baseline przed/po zmianie produkcyjnej. V86 jest stabilne między dwoma dodatkowymi przebiegami; pozostałe czasy StepBatch różnią się między przebiegami do ok. 13%. Ten rozrzut został zapisany jako ograniczenie baseline'u. Pierwsze globalne `topN` nie izolowało wątku workloadu, ale późniejsza analiza Speedscope per-thread daje CPU_TIME i hot methods dla CPU-only, `Machine.Run` oraz działającej aplikacji.

### Machine.Run

Testy `Run486Dx2_*` w `Pc386MachineTests.cs` wykonują `Machine.Run` dla 20 mln cykli po 200 tys. cykli rozgrzewki. Każda z pięciu prób sprawdza `BudgetReached`, postęp liczby instrukcji, brak shutdownu i zgodność EAX z danymi RAM na końcu pętli. Wyniki Release, best/mediana:

| Obciążenie | Best / mediana | M cykli/s best / med | M instr./s best / med | Czas rzeczywisty 66 MHz (best) | Min. alokacje |
|---|---:|---:|---:|---:|---:|
| RAM32 real mode | 260,5 / 320,1 ms | 76,77 / 62,48 | 54,84 / 44,63 | 116,3% | 40 B |
| V86 z pagingiem | 270,6 / 277,5 ms | 73,92 / 72,08 | 52,80 / 51,48 | 112,0% | 40 B |

Polecenie:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/WpfApp4.Emu.Machines.Pc.Tests.csproj -c Release --no-restore -m:1 -nr:false --nologo -v quiet --filter 'FullyQualifiedName~Run486Dx2_' --logger 'console;verbosity=detailed'
```

### Uwagi o rozrzucie i ograniczenia profilu T01

- Dwa dodatkowe pełne Release przebiegi Step/StepBatch na i5-10400F opisują rozrzut: mediany StepBatch między przebiegami różnią się do ok. 13%; rejestry/Jcc mają największy szum, V86 pozostaje stabilne.
- Profil dla CPU-only i `Machine.Run` został ponownie zebrany bezpośrednio na procesie `testhost.exe`; wynik `topN` nadal agreguje runnera, ale konwersja do Speedscope pozwala odseparować wątek z workloadem.
- Benchmark `Step()` kontra `StepBatch()` dla czterech workloadów przechodzi i jest zapisany powyżej; wyniki są baseline'em porównawczym z jawną zmiennością, a nie gwarancją stabilnej przepustowości każdej próby.
- Dwa 12-sekundowe profile działającego PC 486DX2 zebrano podczas FreeDOS `DIR C:\\ /S`; powtarzają się udział CPU i kolejność gorących ścieżek w wątku maszyny. Zawieszenie gościa na `Press any key` zatrzymywało komendę DOS, ale emulator nadal wykonywał ciągły run loop.
- Windows Performance Recorder ma profil `CPU`, ale start ETW zwrócił `0xc5585011`; token procesu nie zawiera `SeSystemProfilePrivilege`. Ponowienie `wpr -start CPU -filemode` z żądaniem podwyższenia uprawnień również zakończyło się `Failed to enable the policy to profile system performance` / `0xc5585011`. To ogranicza kernelowe ETW, lecz nie blokuje profili .NET per-thread powyżej.

Pierwsze profile z `dotnet-trace 11.0.756701`, profil `dotnet-sampled-thread-time`, Release:

| Proces i czas | Najważniejsze próbki | Interpretacja |
|---|---|---|
| Testy CPU I80486, 2 s | `Cpu80386.StepBatch`: 7,43% inclusive, 6,01% exclusive; `ExecuteFastCore`: 1,39% / 0,92% | Testhost obejmuje też runner i oczekiwanie; wskazuje ścieżkę CPU, ale udziałów nie traktować jako profilu samego workloadu. |
| Testy `Machine.Run`, 3 s | `Cpu80386.StepBatch`: 1,07% / 0,85%; pozostałe próbki głównie `WaitHandle`/`Monitor`/socket wait | Dwa testy przebiegły, lecz profil jest zdominowany przez czas runnera i nie izoluje kosztów `Machine.Run`. |
| Aplikacja, 5 s od startu | `AssemblyLoadContext.LoadFromAssemblyPath`: 18,31% / 18,30%; `ModuleLoader.LoadModules`: 20,01% inclusive; `App.BuildHost`: 20,05% inclusive | To profil startu. Pokazuje ładowanie modułów, nie pracę emulatora po uruchomieniu. |

Pliki `.nettrace` analizowano `dotnet-trace report ... topN`; wadliwy, przerwany trace z krótkiego testu odrzucono. Dwa testy `Machine.Run` zaliczyły się (2/2), a pełny projekt I80486 zaliczył 193 testy, 4 pominięte. Nie zmieniano kodu na podstawie tych profili.

Ponowny pomiar podpiął `dotnet-trace` bezpośrednio do właściwego `testhost.exe`: `dotnet-trace collect --process-id <testhost PID> --profile dotnet-sampled-thread-time --duration 00:00:05 --output paired-workload-profile-testhost.nettrace`, następnie `dotnet-trace convert paired-workload-profile-testhost.nettrace --format Speedscope --output paired-workload-profile-testhost`. Dla `Machine.Run` użyto jednej sekundy na `Run486Dx2_Ram32Loop`; trace REP był podpięty na jedną sekundę do testu `StepSlice_RepMovsd_ShouldReportBestOfFive`. Globalne `report topN` miesza worker z wątkami oczekującymi, dlatego ślad przekonwertowano do Speedscope i liczono próbki tylko w wątku zawierającym metodę konkretnego testu. Udziały poniżej są metodami inkluzywnymi względem `CPU_TIME` tego jednego wątku (metody zagnieżdżone, więc procentów nie należy sumować):

| Workload i ślad | CPU_TIME w wątku testu | Metoda | Udział CPU_TIME |
|---|---:|---|---:|
| Sparowane `Step()`/`StepBatch()`, 5 s | 4 349,5 ms | `StepSlice` | 64,8% |
|  |  | `StepSliceCore` | 38,4% |
|  |  | `StepBatch` | 32,4% |
|  |  | `ExecuteFastCore` | 4,9% |
| PC `Machine.Run` RAM32 real, 1 s | 307,4 ms | `Machine.RunFastCore` | 87,3% |
|  |  | `Cpu80386.StepBatch` | 61,5% |
|  |  | `Cpu80386.ExecuteFastCore` | 18,8% |

CPU-only, `Machine.Run` i działająca aplikacja mają zidentyfikowane hot methods względem CPU_TIME właściwego wątku. Dwa profile aplikacji na tym samym FreeDOS workloadzie potwierdzają zbliżony rozkład ścieżek. Rozrzut CPU-only jest opisany powyżej; T01 spełnia zakres profilowania, pomiarów i powtarzalnych poleceń. Brak `SeSystemProfilePrivilege` nadal blokuje kernelowy ETW CPU, nie zaś analizę próbek .NET per-thread.

### Profil uruchomionego PC 486DX2

W aplikacji Release uruchomiono preset `pc486dx2-vga`: Generic PC 486, Intel 80486DX2 przy 66 MHz, RAM 16 MB, FreeDOS 2043. Gość wykonał tylko-odczytowe `DIR C:\ /S` na dysku C:; po stronach wyników czekał na klawisz. Host-folder pozostawał bez zgody. Tryb szybkości emulacji był ustawiony na `realtime` (100%).

| Pomiar | Wynik |
|---|---|
| Wskaźnik aplikacji | `66 MHz • 42,4 FPS (71%) • 11482,4M cyc` |
| 6 kolejnych próbek po skanowaniu | 42,0–42,2 FPS, czyli 70% nominalnych 60 FPS |
| Trace procesu WpfApp4 | 2 × 12 s, `dotnet-sampled-thread-time`, analizowane per-thread Speedscope |
| WpfApp4, pętla PC aktywna przy promptcie DOS | 6 próbek: 101,8–109,0% jednego logicznego procesora; średnio 105,0% (8,8% z 12 procesorów logicznych) |
| WpfApp4, PC zatrzymany przez runtime MCP | po pierwszej próbce przejściowej: 3,1%, 1,6%, 1,5% jednego logicznego procesora |
| WpfApp4, PC wznowiony | 4 próbki: 100,4–105,1%, średnio 102,3%; telemetryczny FPS wrócił do 42,8 (71%) |
| `CPU_TIME` w wątku emulatora | 12 026,9 ms / 12 037,2 ms |
| `Machine.RunFastCore` | 12 016,3 ms / 12 026,5 ms (99,9% w obu trace'ach) |
| `Cpu80386.StepBatch` | 4 338,5 ms / 4 226,1 ms (36,1% / 35,1%) |
| `Cpu80386.StepSliceCore` | 1 132,5 ms / 1 153,9 ms (9,4% / 9,6%) |
| `Machine.AdvanceDevices` | 7 668,7 ms / 7 794,7 ms (63,8% / 64,8%) |
| `PcmRing.Write` | 7 494,1 ms / 7 616,7 ms (62,3% / 63,3%) |
| `PcEmulatorSession.StepFrame` | 12 033,3 ms / 12 040,4 ms |

Wskaźnik 71% to `fps / nominalFps * 100`, czyli udział emulowanych 60 klatek/s, a nie użycie CPU hosta. Wcześniejszy globalny `topN` łączył wątki i zawyżał udział oczekiwania; dwukrotna analiza profilu wątku `StepFrame` pokazuje powtarzalną pracę pętli, CPU i audio. `PcmRing.Write` oraz `Cpu80386.StepBatch` są dużymi składowymi czasu tego wątku, ale profil nie rozstrzyga, która pojedyncza metoda odpowiada za brakujące 29% FPS. Pomiar aktywnej pętli przy promptcie wskazuje około jednego logicznego procesora, a po `stop` spada do 1,5–3,1%. Nie używam krótkiego pomiaru `unlimited` (41,3 FPS) do wnioskowania o maksymalnej przepustowości. WPR CPU nadal nie startuje bez `SeSystemProfilePrivilege` (`0xc5585011`), więc brak kernelowego ETW.

Weryfikacja bieżącego worktree: cztery przypadki CPU-only i cztery dopasowane porównania Step/StepBatch przechodzą w Release (8/8); oba `Machine.Run` przechodzą (2/2), a pełny projekt I80486 — 202 zaliczone, 4 pominięte, 0 błędów. Debug fallback audit dla czterech workloadów: po 20 000 cykli każdy, `halt=False`, 0 mode-ineligible i brak fallback opcode. Uruchomiony PC 486DX2 odtworzył wskazanie 70–71%; pomiar procesu wiąże ten spadek z aktywną pętlą emulacji i obciążeniem jednego logicznego procesora. T01 jest ukończone; ranking z dwóch profili wskazuje udziały CPU_TIME, lecz nie wyjaśnia całej różnicy do nominalnych 60 FPS.

## T02 — test różnicowy

Dodano test porównujący `Step()` z `StepBatch()` dla deterministycznej sekwencji MOV/ADD/store/NOT/INC/HLT oraz test seeded z `Random(0x486)` i 96 losowanymi MOV/ADD rejestrów. Oba porównują stan architektoniczny i cykle. Są też porównania MOV przecinającego granicę strony kodu, instrukcji na ostatnim dozwolonym offsecie CS, faultu #UD, bezpośredniej zmiany bajtu RAM, krótkiego budżetu, pending NMI i IRQ, izolowanego HLT, zmiany mapowania A20, TF/RF, shadow po STI, SMC przez alias fizyczny oraz restore po zmianie kodu.

Licznik diagnostyczny jest kompilowany wyłącznie w `DEBUG`; w Release pola i inkrementacje są usunięte przez preprocesor. Audyt czterech benchmarkowych pętli w Debug wykonał po 20 000 cykli każda (halt=False): register/Jcc EIP=0x200, RAM real EIP=0x1FF, V86 paged EIP=0x1FF, protected flat EIP=0x200. We wszystkich `mode-ineligible=0` i licznik dekodowanych fallbacków opcode był pusty. W tych pętlach raport top fallbacków jest więc pusty; nie wynika z tego brak fallbacków w innych workloadach.

T02: testy różnicowe i debugowy raport fallbacków dla wskazanych workloadów są gotowe. Liczniki nie istnieją w Release. Nie zmieniano zachowania produkcyjnego CPU.

Weryfikacja T02: `dotnet test tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests/WpfApp4.Emu.Cpu.I80486.Tests.csproj -c Release --no-restore -m:1 -nr:false --nologo -v quiet` — 192 zaliczone, 4 pominięte, 0 błędów. Debug-only raport: 4/4 workloady wykonały 20 000 cykli; 0 fallbacków dekodera i 0 niekwalifikujących się fallbacków w tym zakresie.

T02 jest technicznie ukończone. Zależność od T01 została uzupełniona i udokumentowana; EPIC pozostaje otwarty do wykonania dalszych zaplanowanych etapów.

## T03 — builder bloków

Dodano niezależny builder, który czyta wyłącznie dostarczony bufor aktualnie zmapowanej strony kodu i korzysta z istniejącego `TryPopulateDecodeCache`. Zwraca maksymalnie 16 elementów z EIP/offsetem strony, dokładnymi bajtami i metadanymi `DecodedInsn`, wraz z sumą base cycles. Whitelist obejmuje NOP, MOV register, podstawowe ALU register (ADD/SUB/AND/OR/XOR/CMP/TEST) oraz INC/DEC register; dopuszcza operand-size `66`, zatrzymuje się przed pamięcią, sterowaniem, nieobsługiwanymi prefixami i niepełną instrukcją. Builder nie zmienia stanu CPU i nie jest podłączony do `StepBatch`.

Release: pełny projekt `WpfApp4.Emu.Cpu.I80386.Tests` — 343 zaliczone, 2 pominięte, 0 błędów; w tym 10 dedykowanych testów buildera. Pokryte są tryby 16/32-bit, prefix `66`, whitelist, CS limit, ucięta instrukcja na końcu strony i limit 16. Nie mierzono wydajności, bo builder nie jest podłączony do ścieżki wykonania.

## T04 — ograniczony cache dekodowanych bloków (weryfikacja końcowa)

Cache ma 64 sloty direct-mapped, po 16 wpisów na slot. Klucz zawiera liniową stronę, bazę strony fizycznej, początkowy EIP bloku, bazę i limit CS, tag trybu, domyślne rozmiary operandów/adresu, paging, uprawnienie user i stan A20. Każdy hit sprawdza dokładne bajty wszystkich instrukcji w aktualnym buforze strony; hash ani hook zapisu nie są dowodem ważności. Przy kolizji nowy wpis zastępuje slot deterministycznie. Nie ma hitowej alokacji. Wywołujący musi przed cache lookupem wykonać istniejące tłumaczenie i sprawdzenie uprawnień pobrania kodu.

Testy pokrywają hit/miss, każdy kontekst klucza, zmianę bajtów na początku/środku/końcu bloku, alias fizyczny, zmianę zawartości po reset/restore oraz kolizję i ewikcję. Testowana jest ta sama walidacja dla 80386 i 80486DX2. Cache nie jest podłączony do wykonania i nie emituje kodu.

Release, host i5-10400F/.NET 10: po dodaniu początkowego EIP do klucza cache, 250 000 powtórnych walidacji bloku 16 NOP dało best-of-five 13,12 ms, medianę 13,27 ms, 19,05 mln lookupów/s i 0 B alokacji. Próba wykonana razem z budowaniem dała 83,11 ms best; powtórzenie bez budowania ustabilizowało się w okolicy 13 ms. To izolowany koszt cache lookup/byte-validation, nie zysk całej emulacji.

Weryfikacja Release: `WpfApp4.Emu.Cpu.I80386.Tests` — 362 zaliczone, 2 pominięte; `WpfApp4.Emu.Cpu.I80486.Tests` — 192 zaliczone, 4 pominięte; oba bez błędów.

## T05 — interpreter blokowy (odrzucony eksperyment)

Próba opt-in używała istniejącego `ExecuteFast`, cache z T04 oraz bloków wyłącznie register/ALU. Przy nieaktywnym cache i przerwaniach/trapach odroczono wykonanie do istniejącej ścieżki; budżet zachowywał pojedynczy instrukcyjny overshoot. Różnicowe testy rejestrów i granicy budżetu przechodziły na 80386 i 80486DX2.

A/B na pętli rejestrowej (5 mln cykli, warm-up 1 mln, pięć pomiarów, Release, i5-10400F/.NET 10): funkcja wyłączona 77,37 ms best / 77,74 ms mediana / 64,62 M cykli/s; włączona 122,85 ms / 123,34 ms / 40,70 M cykli/s. Oba warianty miały 0 B alokacji. Interpreter blokowy był wolniejszy, więc podłączenie do `StepBatch` i testowy przełącznik zostały wycofane. Nie ma zmiany domyślnej ścieżki CPU.

Po wycofaniu ponowiono istniejący CPU-only best-of-five: register/Jcc 97,09 M cykli/s best (20,6 ms, pojedynczy szybki outlier), 68,5 ms mediany i 808 B; real RAM 53,19 M, V86 paging 49,69 M, protected flat 134,40 M cykli/s; ostatnie trzy miały po 40 B. Wyniki są zgodne z rozrzutem bazowym; ścieżka domyślna nie zawiera już żadnego bloku warunkowego dla eksperymentu.

## T06 — JIT IL (odrzucony eksperyment)

Dodano eksperymentalny `Cpu80386.BlockJit.cs` z `DynamicMethod`/`ILGenerator`, typowanym delegatem dla całego bloku register-only oraz cache direct-mapped o stałej pojemności. Cache ma próg hotness 8, waliduje bajty przed trafieniem i odsyła do interpretacji przy braku dynamic code lub błędzie kompilacji. Delegat zachowuje stan EIP, rozlicza cykle po każdej instrukcji, sprawdza przerwanie i budżet na granicy instrukcji oraz zwraca liczbę ukończonych instrukcji przy częściowym bloku. Kod nie został podłączony do `StepBatch`; po wyniku ujemnym pozostaje wyłącznie eksperyment dostępny dla testów.

Test porównuje trzy tryby na identycznej pętli 20 mln instrukcji (5 mln razy `INC EAX; ADD EAX,1; AND EAX,0x7F; JMP`), i5-10400F/.NET 10 Release, best-of-five. Sprawdza końcowe EAX, EIP, EFLAGS i cykle dla `StepBatch`, interpretowanego bloku oraz JIT. Dodatkowy test wykonuje tylko pierwszą instrukcję bloku przy budżecie 1 i porównuje stan po częściowym wykonaniu, bez ponownego odtwarzania bloku.

| Wariant | Best | Mediana | M instrukcji/s | M cykli/s | RT @66 MHz | Min. alokacje |
|---|---:|---:|---:|---:|---:|---:|
| `StepBatch` | 304,13 ms | 304,71 ms | 65,76 | 65,76 | 99,6% | 40 B |
| Interpretacja bloku | 341,98 ms | 343,73 ms | 58,48 | 58,48 | 88,6% | 40 B |
| JIT IL | 506,61 ms | 508,08 ms | 39,48 | 39,48 | 59,8% | 40 B |

Zimna kompilacja cache zajęła 3,696 ms. Po rozgrzaniu test odnotował 30 000 001 trafień, jedną ewikcję, zero niezgodności bajtów i zero fallbacków. JIT był o 48% wolniejszy od interpretacji bloku i o 66% wolniejszy od `StepBatch`; eksperyment został odrzucony bez integracji ani rozszerzeń. Nie wprowadzono mierzalnego kosztu do domyślnej ścieżki CPU.

## T07–T09 — dalsze rozszerzenia blokowe (nieplanowane)

T07 nie ma szybszego zaakceptowanego block backendu: T05 i T06 przegrały z istniejącym `StepBatch`. Dlatego nie dodano terminalnego Jcc/JMP do odrzuconej ścieżki ani nie rozszerzano ALU. T08 i T09 zależą od tego backendu; bez niego nie dodano blokowych odczytów, zapisów ani write-watch. Issues #56–58 zamknięto jako `not_planned`; checklisty są zaznaczone jako rozliczone, bez twierdzenia o wdrożeniu optymalizacji.

## T10 — REP i ścieżka pamięci

Dodano izolowany benchmark `Cpu80486PerformanceTests.StepSlice_RepMovsd_ShouldReportBestOfFive`: 128 sekwencji po 500 000 dwordów przez `REP MOVSD`, 32-bitowy płaski tryb chroniony, gęsty RAM. Jedna próba rozgrzewa ścieżkę, następnych pięć raportuje best/medianę. Test sprawdza każdą granicę REP (ECX, ESI, EDI, EIP, fault/shutdown), cykle i pełną zgodność danych. `StepSlice(3 500 000)` zużywa 3 499 998 cykli; liczę przepustowość z faktycznego wyniku CPU, bez zmiany modelu cykli.

Release, i5-10400F/.NET 10.0.16: **441,9 / 444,1 ms best/mediana**, **144,84 / 144,13 M iteracji/s**, **579,37 / 576,50 MB skopiowanych danych/s**, **1013,90 / 1008,88 M cykli/s**, **0 B** minimalnych alokacji. Polecenie: `dotnet test tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests/WpfApp4.Emu.Cpu.I80486.Tests.csproj -c Release --no-restore -m:1 -nr:false --nologo -v quiet --filter FullyQualifiedName~StepSlice_RepMovsd_ShouldReportBestOfFive --logger 'console;verbosity=detailed'`.

Trace 3 s z `Microsoft-DotNETCore-SampleProfiler` podczas tego testu zaliczył test 1/1; globalne `topN` pokazało `Cpu80386.ExecuteString` 6,02% inclusive / 6,01% exclusive, `RunRepMovsdSample` 6,11% / 0,04%, ale pozostałe próbki zdominowały oczekiwania testhosta. Powtórny 1-sekundowy trace podpięty do `testhost.exe`, rozbity per-thread w Speedscope, wskazał w wątku benchmarku 409,3 ms `CPU_TIME`: `ExecuteString` 385,9 ms, czyli **94,3% CPU_TIME**; `StepSlice`/`StepSliceCore` po 95,4%. To potwierdza hot spot w REP dla zmierzonego płaskiego, gęstego workloadu. Brak uprawnienia `SeSystemProfilePrivilege` nadal blokuje kernelowy WPR CPU, ale nie jest już wymagany do wskazania REP hotspota w testowym workloadzie.

#### REP MOVSD w gęstym RAM — wynik przed/po

Dodano wąski fast path dla powtarzanego 32-bitowego MOVSD z 32-bitowym adresem, DF=0, bez paging/#AC, z poprawnymi cache segmentów. Kopiuje wyłącznie cały chunk w bezpośrednio dostępnym, ciągłym `DenseRam` poza zakresem overlapu. Inne przypadki wracają do dotychczasowej pętli. Ścieżka rozlicza te same iteracje i cykle, zachowuje indeksy, ECX oraz EIP kontynuacji.

| Przebieg Release | Best / mediana | M iteracji/s best / med | MB/s best / med | Alokacje | Wykonane cykle |
|---|---:|---:|---:|---:|---:|
| przed | 441,9 / 444,1 ms | 144,84 / 144,13 | 579,37 / 576,50 | 0 B | 447 999 744 |
| po A | 9,0 / 9,9 ms | 7 119,89 / 6 436,88 | 28 479,57 / 25 747,53 | 0 B | 447 999 744 |
| po B | 9,7 / 9,8 ms | 6 612,59 / 6 556,84 | 26 450,38 / 26 227,36 | 0 B | 447 999 744 |
| po C | 8,7 / 9,6 ms | 7 381,52 / 6 644,86 | 29 526,08 / 26 579,45 | 0 B | 447 999 744 |
| po D — powtórzenie weryfikacyjne | 9,4 / 10,6 ms | 6 783,18 / 6 012,66 | 27 132,73 / 24 050,66 | 0 B | 447 999 744 |

Każdy przebieg używa tego samego testu: 64 mln dwordów, 5 rozgrzewek i 5 pomiarów. Mediana median czterech przebiegów po zmianie wynosi 9,85 ms, około 45,1x szybciej niż mediana przed zmianą 444,1 ms. Cztery testy graniczne pokrywają kontynuację po budżecie, overlap z kopiowaniem do przodu, DF=1 i paged source/destination przecinające nieciągłe granice stron — 4/4. Pełny Release I80386 — 363 zaliczone, 2 pominięte; I80486 — 202 zaliczone, 4 pominięte; PC `Run486Dx2_` — 2/2.

## T11 — integracja, regresja i backend domyślny

Pełna Release regresja wykonana sekwencyjnie dla komponentów 80386, 80486, maszyny PC i modułu PC (wszystkie z `--no-restore -m:1 -nr:false`):

| Projekt testowy | Wynik |
|---|---:|
| `WpfApp4.Emu.Cpu.I80386.Tests` | 363 zaliczone, 2 pominięte |
| `WpfApp4.Emu.Cpu.I80486.Tests` | 202 zaliczone, 4 pominięte |
| `WpfApp4.Emu.Machines.Pc.Tests` | 561 zaliczone, 4 pominięte |
| `WpfApp4.Modules.Pc.Tests` | 367 zaliczone, 0 pominiętych |

Cały łańcuch zakończył się bez błędów; pominięcia w projekcie maszyny PC są testami oznaczonymi `[SKIP]` dla opcjonalnych obrazów BIOS/idle. Świeży Release build MCP zgłosił moduł IBM PC i preset `pc486dx2-vga`. Lokalny FreeDOS 2043, HimemX i Jemm386 5.86 uruchomiły się. Pierwsze próbki `DIR C:\ /S` wyniosły 40,2–40,6 FPS, ale późniejszy izolowany A/B z tym samym testem odtworzył około 70% w obu buildach; pierwszych krótkich próbek nie używam do wniosku o regresji. Proces WpfApp4 zużył 102,2% jednego logicznego procesora w 5 s; od startu świeżej instancji `logs_read` nie znalazł błędów. Per-thread trace 12 s: `CPU_TIME` 12 035,7 ms, `Machine.RunFastCore` 12 023,0 ms (99,9%), `Cpu80386.StepBatch` 4 599,6 ms (38,2%), `Cpu80386.StepSliceCore` 1 282,8 ms (10,7%), `Machine.AdvanceDevices` 7 421,8 ms (61,6%), `PcmRing.Write` 7 328,6 ms (60,9%). `DIR C:\DOS4GW.EXE /S` zwróciło `File not found`. Drugi lokalny obraz `win311-hdd-60mb.img` ma ślady DOS/4GW, ale plan weryfikacji 386 wskazuje, że pochodzenie/licencja obrazu MS-DOS 6.22 nie są udokumentowane, więc nie użyłem go jako legalnie potwierdzonej próbki.

Rekomendacja: pozostawić `StepBatch` jako domyślny backend CPU. Interpreter blokowy T05 był wolniejszy od `StepBatch` (mediana 343,73 ms vs 304,71 ms), a JIT IL T06 wolniejszy o około 66% (508,08 ms vs 304,71 ms); żaden nie uzasadnia włączenia. T07–T09 pozostają rozliczone jako `not_planned`. Wąska specjalizacja REP MOVSD z T10 pozostaje aktywna tylko dla sprawdzonych warunków DenseRam/DF=0/bez paging i alignment check; ma powtarzalny zysk 45,1× medianowo, 0 B i identyczny budżet cykli.

Test DOS/4GW (30.12.2026): lokalny `artifacts/at286-luna-work/watcom.exe` ma MD5 `6316f454f732b0705ebfe2a278dc1e59`, zgodne z planem weryfikacji 386. Wyodrębniony `binw/dos4gw.exe` ma SHA-256 `b8265123ac8a189637448618409ef3ecd2e9f3e1a47062c685a02240f688dec1`, również zgodne z planem. Do osobnej kopii obrazu FreeDOS skopiowałem tylko `DOS4GW.EXE` i repozytoryjny `DOS4GWRT.EXE`; kopię podłączyłem do `pc486dx2-vga` jako tylko do odczytu. Uruchomienie `DOS4GWRT.EXE` z katalogu `C:\WPFAPP` zakończyło się `DOS4GW PASS: 4194304 bytes`. Bieżące logi Error od 19:00Z: 0.

Powtórka na pierwotnym obrazie FreeDOS, tym samym Release i `pc486dx2-vga`, z `DIR C:\ /S >NUL`: osiem kolejnych odczytów `TelemetryText` wyniosło 40,5; 40,5; 40,5; 40,5; 40,8; 40,8; 40,7; 40,7 FPS (mediana 40,65; UI zaokrągla do 68%). Okno pomiaru trwało 10,23 s; CPU procesu WpfApp4 wzrósł o 10,77 s, czyli 105,3% jednego logicznego procesora. Poprzedni świeży przebieg z wyjściem ekranowym miał 40,2–40,6 FPS, więc wyniki bieżącego buildu powtarzają się w zakresie 67–68%.

Właściwy odczyt FPS jest w `TelemetryText` i `PerformanceBadgeText`; `ui_inspect_tree` wymaga `maxDepth=30`. `MachineSpeedToggle=100%` opisuje tryb realtime, nie osiągnięte FPS. `renderer_capture` zwraca osobny, nieaktywny `aspectcalibrationgrid`, więc jego zerowe metryki nie dotyczą PC. Pierwsze późniejsze próby A/B odrzuciłem: VM current i baseline nie były wtedy zawsze wyłączane naprzemiennie, więc część próbek obejmowała równoległe skanowanie obu VM-ów. Nie używam ich do wniosku.

#### Izolowany A/B PC 486DX2 — `DIR C:\ /S >NUL`

Porównałem bieżący Release procesu `C:\Users\przem\source\wpfApp4\src\WpfApp4\bin\Release\net10.0-windows\WpfApp4.exe` z HEAD `a11b020d` w osobnym buildzie `artifacts/t11-baseline-head/out`. DLL CPU 80386 różnią się: current `D395CDA99BEE968947527C7B4FFD019653D16499A381FD3F9D483D977E7350DB`, baseline `B36013B48F62A5BFC97903A2027F9E42587DC2F1EB8A9B462046D5F520CC57C1`. Oba MCP potwierdziły profil `pc486dx2-vga`, 80486DX2 66 MHz, 16 MB RAM oraz FreeDOS 2043, HimemX i Jemm386 5.86. W każdej próbie oba VM-y były najpierw wyłączone, następnie uruchamiałem tylko mierzony VM, bootowałem do `C:\>`, ustawiałem realtime, wysyłałem identyczne `DIR C:\ /S >NUL`, czekałem 3 s i pobierałem 10 próbek FPS co około sekundę. Procesowy CPU mierzony był na PID-ie właściwego buildu. Współbieżnego skanowania VM-ów nie było.

| Wariant | Próba | FPS: mediana / średnia | CPU procesu (% jednego rdzenia) |
|---|---:|---:|---:|
| baseline HEAD `a11b020d` | 1 | 42,30 / 42,17 | 117,3% |
| baseline HEAD `a11b020d` | 2 | 41,30 / 41,21 | 125,6% |
| current Release | 1 | 42,60 / 42,29 | 119,4% |
| current Release | 2 | 42,05 / 41,75 | 118,0% |

Mediana median prób wynosi 41,80 FPS dla baseline i 42,33 FPS dla current (+1,3%). Średnia średnich wynosi 41,69 i 42,02 FPS (+0,8%). Zakresy próbek zachodzą na siebie, a CPU nie wskazuje na dodatkowe obciążenie current. To nie pokazuje mierzalnej regresji całej maszyny; wcześniejsze 67–68% nie odtworzyło się w kontrolowanym A/B, a wyniki 70–71% potwierdziły się. Nie przypisuję wcześniejszego rozrzutu T10: `DIR` działa w DOS real mode, fast path T10 wymaga 32-bitowego `REP MOVSD` w trybie chronionym. Przyczyna części chwilowych wahań FPS podczas długiego skanowania nie jest potrzebna do rozstrzygnięcia różnicy między buildami.

T11 jest zweryfikowane: regresja Release, runtime PC/FreeDOS/Jemm386, legalny test DOS/4GW i izolowany A/B całej maszyny są zaliczone. Backend `StepBatch` pozostaje domyślny; eksperymentalne bloki/JIT nie dają zysku. Wąski T10 ma powtarzalne 45,1× w swoim teście deterministycznym, bez alokacji i ze zgodnym budżetem cykli.
