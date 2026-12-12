# Projekt: generyczny mechanizm Custom CPU

## Cel i zakres

Mechanizm do budowania nowych procesorów jako klas z gotową konfiguracją bazową, w których nadpisuje się tylko to, co się różni (wariant, rewizja, klon). Ma skracać drogę do nowego CPU na poligonie (zob. kartę „project-is-testbed"), bez kopiowania całego rdzenia, i dawać jeden wspólny wzorzec zamiast dzisiejszych ad hoc mechanizmów (`Cpu6502Variant`, `Cpu80386Model`, brak wyboru w Z80/68000/6809).

Obejmuje: bazę `CpuBase<TConfig>`, rekord konfiguracji, tabelę opkodów, punkty nadpisania, kontrakty z `WpfApp4.Emu.Abstractions` (`ICpuCore`, `IBus`, `IInterruptible`, `CpuSnapshot`), pilota (8080 oraz 8085 jako jego wariant), testy i dokumentację.

Poza zakresem: przepisanie istniejących rdzeni (6502, Z80, 68000, x86 zostają, bo są dopracowane i zmierzone pod wydajność); zewnętrzny opis CPU w JSON lub DSL; edytor w UI; wybór wariantu przez MCP (osobny krok po pilocie).

Anty-cele (porażka, nawet gdyby CPU działały): mechanizm wolniejszy od ręcznie pisanego rdzenia o ponad pomiarowy próg uzgodniony w planie; abstrakcje, które trzeba obejść przy pierwszym prawdziwym wariancie; alokacje w pętli wykonania.

## Stan

projekt, wdrożony. Aktualizacja: 2026-12-11. Zadania 1-7 planu wykonane (baza, tabela opkodów, pilot 8080/8085, testy różnicowe, bramka wydajności, pomiar reguły), dokumentacja działającego mechanizmu (zadanie 8): [custom-cpu-framework.md](../custom-cpu-framework.md). Pełna weryfikacja rozwiązania (`dotnet build` i `dotnet test WpfApp4.slnx`) czeka na kontrolera. W implementacji baza ma postać `CpuBase<TSelf, TConfig>` (CRTP), a handler tabeli to `delegate*<TSelf, int>` zwracający cykle dodatkowe; pozostałe decyzje bez zmian.

## Decyzje użytkownika

- CPU jako klasa z predefiniowaną konfiguracją i nadpisaniem części według potrzeby, nie opis zewnętrzny (2026-12-11).
- Podejście A: klasa bazowa z tabelą opkodów (wskaźniki do funkcji), nie generyczny rdzeń specjalizowany typem (2026-12-11).
- Wydajność ma pierwszeństwo: czasem lepiej nadpisać metodę wirtualną, niż aktualizować tabelę (2026-12-11).

## Podejścia rozważone

| Podejście | Zalety | Koszt | Wynik |
|---|---|---|---|
| **A. Baza z tabelą opkodów + konfiguracja + metody wirtualne** | prosta, czytelna, zgodna z `CpuVariant` w 6502, brak alokacji | jedno wywołanie pośrednie na instrukcję | **wybrane** |
| B. `CpuCore<TIsa>` ze statycznymi abstrakcjami | JIT wstawia wywołania inline | trudniejsze, więcej czasu JIT, gorszy debugging | dalsza opcja, jeśli pomiar wskaże A jako wąskie gardło |
| C. Opis deklaratywny (JSON/DSL) + interpreter | najłatwiejsze tworzenie bez kodu | najwolniejsze, sprzeczne z wyborem użytkownika | odrzucone |

## Projekt

### Warstwy

- `CpuBase<TConfig>`: abstrakcyjna klasa z cyklem wykonania (fetch, dekod przez tabelę, wykonanie, obsługa przerwań), rejestrami i licznikami cykli. Implementuje `ICpuCore` i `IInterruptible`.
- `TConfig`: rekord opisujący stały kształt CPU: szerokość rejestrów i magistrali, nazwy i maski flag, tabela cykli, wektory resetu i przerwań, zestaw opkodów bazowych.
- Tabela opkodów: tablica wskaźników `delegate*<TCpu, void>` indeksowana bajtem opkodu (lub tabele prefiksowe), budowana raz w konstruktorze. Brak LINQ, domknięć i alokacji w pętli.
- Punkty nadpisania: metody `virtual`/`protected` wywoływane ze wspólnej ścieżki. Klasy wariantów są `sealed`, żeby JIT mógł je dewirtualizować.

### Reguła wyboru: tabela czy metoda wirtualna

- Zmiana **przypisania opkodu** (wariant dodaje lub podmienia kilka opkodów): podmiana wpisu w tabeli w `OnConfigure`.
- Zmiana **zachowania w obrębie wspólnej ścieżki** (flaga, zawijanie adresu, dodatkowy cykl, kolejność dostępów do magistrali): metoda wirtualna wywoływana w tej ścieżce, bo aktualizacja wielu wpisów tabeli jest wolniejsza i kruchsza.
- Gdy pomiar wskaże inaczej, rozstrzyga pomiar. Każda decyzja ma marker `// perf-reviewed YYYY-MM-DD: <co i zmierzone X -> Y>`.

### Stan i zapis

`CaptureState`/`RestoreState` bazy obejmują rejestry i liczniki; podklasa dopisuje swój stan przez zdefiniowany hak. Format wersjonowany jak w istniejących rdzeniach (`CpuSnapshot`).

### Pilot

8080 jako klasa bazowa (porównanie 1:1 z istniejącym `Cpu8080` i jego testami) oraz 8085 jako wariant (opkody RIM i SIM, inne czasy, dodatkowe flagi i przerwania). Kryteria: (1) test różnicowy: ta sama sekwencja programów daje identyczny stan co `Cpu8080` dla rozkazów wspólnych; (2) testy 8080 (`cpudiag`, `zexdoc` jeśli dostępne lokalnie) zielone; (3) benchmark tego samego rodzaju co `Cpu8080PerformanceTests`: nowy rdzeń nie wolniejszy niż umówiony próg i 0 B alokacji w pętli; (4) 8085 jest w całości klasą z kilkoma nadpisaniami, bez kopiowania ciała 8080.

## Pozostawione wykonawcy

Nazwy typów i plików, kształt rekordu `TConfig`, mechanizm prefiksów w tabeli, sposób zgłaszania przerwań (zgodny z `IInterruptible`), próg wydajności w pilocie, projekt testowy (`WpfApp4.Emu.Cpu.Framework.Tests`), czy pilot leży w osobnym projekcie `WpfApp4.Emu.Cpu.Framework`.

## Powiązane materiały

- [Cpu6502Variant i CpuVariant](../../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/CycleExact/CpuVariant.cs): istniejący mechanizm wariantu w 6502
- [Projekt NES](../nes/specs/2026-12-11-nes-design.md): konsument rdzenia 6502 (wariant `Ricoh2A03`)
- Wcześniejsze próby właściciela: `E:\emulators\cpu-abstraction-inventory.md` (poza repo)
