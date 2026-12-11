# Plan implementacji procesora Intel 80486 (jako rozszerzenie `Cpu80386`)

> **Cel dokumentu:** Kompletna, samowystarczalna czeklista wdrożeniowa do wykonania przez agenta/model realizujący. Każdy punkt zawiera dokładne ścieżki plików, maski bitowe, opkody, wyjątki i kryteria akceptacji.
>
> **Zasada nadrzędna projektu:** `0` ostrzeżeń, `0` błędów kompilacji, `0 B` alokacji na krok w gorącej pętli CPU, brak regresji wydajności dla `80386`, zgodność z dokumentacją Intel486 PRM oraz pełna synchronizacja z konfiguracją PC, testami i checklistą emulacji.
>
> **Wymóg weryfikacji wektorowej:** każdy zaimplementowany element planu musi mieć dedykowane testy wektorowe w oddzielnym projekcie `WpfApp4.Emu.Cpu.I80486.Tests`, referującym wspólny rdzeń 386/486. Dodatkowo po każdym większym fragmencie należy uruchomić `WpfApp4.Emu.Cpu.I80386.Tests` jako kontrolę regresji. Testy jednostkowe/specyfikacyjne nie zastępują wektorów. Dla każdego podpunktu należy odnotować identyfikatory wykonanych wektorów i wynik; sama obecność runnera lub testów ręcznie zapisanych nie oznacza pokrycia wektorowego. Jeżeli wiarygodny korpus wektorów 80486 nie jest dostępny, element może być lokalnie rozwijany i sprawdzany testami jednostkowymi, ale jego kryterium wektorowe pozostaje jawnie niespełnione; nie wolno oznaczać go jako zgodnego ani zamykać etapu.

> **Stan implementacji (2026-12-06):** kod 80486, model 486 w `Pc386Machine`, profil `pc486-vga` i dedykowany projekt testowy są zaimplementowane. Build CPU, modułu PC i aplikacji zakończył się bez błędów (buildy CPU i modułu PC zakończyły się bez ostrzeżeń; build aplikacji również). `WpfApp4.Emu.Cpu.I80486.Tests`: 127/127; `WpfApp4.Emu.Cpu.I80386.Tests`: 332 zaliczone, 1 pominięty (wymaga zewnętrznych wektorów `WPFAPP_SST386`). Test modułu PC: 200 zaliczonych, 2 niepowodzenia dotyczące testu ciszy audio i tekstu odmowy konfiguracji; celowany test 486 przechodzi. Testy mapera PC: 109 zaliczonych, 7 niepowodzeń w starszych asercjach dotyczących konfliktu IRQ, jumperów i luk mapowania; celowany test `pc486-vga` przechodzi. W runtime przez MCP bieżącego workspace profil `pc486-vga` uruchomił się jako `Intel 80486DX`; poprawiono też klasyfikację konfiguracji 486 tak, by używała mappera `Pc386Hardware` (m.in. CD-ROM i folder hosta). Zestawy testów jednostkowych sprawdzają instrukcje, sterowanie, paging, FPU, snapshoty i wydajność; nie są one korpusem wektorów sprzętowych. Wspólny runner dostępny w repozytorium obsługuje 80386EX (`386E`), a wiarygodnego korpusu 80486 nie znaleziono, dlatego kryterium wektorowe i zgodność CPU pozostają otwarte. Pełny build rozwiązania nie był uruchamiany.

---

## 0. Kontekst architektoniczny i decyzje projektowe

- **Podejście:** Rozszerzenie istniejącej klasy `public sealed partial class Cpu80386` w projekcie `src/Emulation/WpfApp4.Emu.Cpu.I80386` o wariant procesora (`Cpu80386Model`), bez dziedziczenia i bez duplikowania dekodera, trybu chronionego, V86 czy stronicowania.
- **Dlaczego `sealed` + parametr modelu zamiast podklasy:**
  1. Brak wywołań wirtualnych w gorącej ścieżce `StepSliceCore` (JIT dewirtualizuje i inlinuje).
  2. Istniejące wywołania `new Cpu80386(bus, ports)` domyślnie tworzą `I80386DX` — 100% wstecznej kompatybilności.
  3. Kod specyficzny dla 486 trafia do nowego pliku częściowego `Cpu80386.I486.cs` oraz minimalnych, bezkosztowych dla 386 punktów zaczepienia w pozostałych plikach.
- **Warianty docelowe (`Cpu80386Model`):**
  - `I80386DX` (domyślny, obecne zachowanie bez zmian)
  - `I80486SX` (rdzeń 486 bez zintegrowanego FPU; opcjonalny 487SX przez `AttachCoprocessor`)
  - `I80486DX` (rdzeń 486 ze zintegrowanym FPU, `ET=1`)
  - `I80486DX2` (rdzeń 486 ze zintegrowanym FPU + obsługa `EFLAGS.ID` i rozkazu `CPUID` jak w późnych SL-enhanced 486DX2)
- **Zasady wydajności (`AGENTS.md`):**
  - Przed pierwszą zmianą w `Cpu80386` zmierz punkt odniesienia `Cpu80386PerformanceTests` w trybie `Release` (najlepszy z 3 uruchomień) i zapisz wynik.
  - Po zakończeniu zmierz ponownie `Cpu80386PerformanceTests` (brak regresji!) oraz nowy `Cpu80486PerformanceTests` (0 B alokacji) i dodaj marker `// perf-reviewed YYYY-MM-DD: ...`.

---

## Etap 1 — Punkt odniesienia (Baseline) i model CPU

- [ ] **1.1. Pomiar bazowy wydajności i stanu testów**
  - [ ] Uruchom `dotnet test tests/Emulation/WpfApp4.Emu.Cpu.I80386.Tests -c Release --filter Cpu80386PerformanceTests --logger "console;verbosity=detailed"` (3 przebiegi) i zanotuj wynik bazowy `M kroków/s` oraz `0 B`.
  - [ ] Zweryfikuj, że obecny `dotnet build WpfApp4.slnx --nologo -v minimal` przechodzi z 0 błędów i 0 ostrzeżeń.

- [ ] **1.2. Definicja wariantu procesora (`Cpu80386Model`)**
  - [ ] Utwórz plik `src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386Model.cs` z enumem:
    - `I80386DX = 0`
    - `I80486SX = 1`
    - `I80486DX = 2`
    - `I80486DX2 = 3`
  - [ ] Dodaj helpery wewnętrzne (np. w `Cpu80386.I486.cs` lub jako metody rozszerzające):
    - `Is486` (`Model != Cpu80386Model.I80386DX`)
    - `HasIntegratedFpu` (`Model is Cpu80386Model.I80486DX or Cpu80386Model.I80486DX2`)
    - `SupportsCpuid` (`Model == Cpu80386Model.I80486DX2`)
    - `ResetEdx` (`I80386DX => 0x0300u`, `I80486SX => 0x0420u`, `I80486DX => 0x0410u`, `I80486DX2 => 0x0430u`; zgodnie z Intel486 PRM Table 10-1: `DH=04h`, `DL=model/stepping`).
    - `DisplayName` (`"Intel 80386"`, `"Intel 80486SX"`, `"Intel 80486DX"`, `"Intel 80486DX2"`).

- [ ] **1.3. Konstruktor i właściwości `Cpu80386` (`Cpu80386.cs`)**
  - [ ] Dodaj opcjonalny parametr `Cpu80386Model model = Cpu80386Model.I80386DX` w konstruktorze `Cpu80386(IBus bus, IPortBus ports, Cpu80386Model model = Cpu80386Model.I80386DX)`.
  - [ ] Przechowuj `public Cpu80386Model Model { get; }` oraz pole `private readonly bool _is486;` i `private readonly bool _supportsCpuid;` (szybkie pola `readonly` bez switchy w gorącej pętli).
  - [ ] Zaktualizuj `public string Name` tak, by zwracało nazwę zgodną z `Model` (`"Intel 80386"` dla 386, `"Intel 80486DX"` itd. dla 486).
  - [ ] Zaktualizuj `RegisterDefinitions`, `GetRegister`, `SetRegister` o rejestry testowe pamięci podręcznej 486: `TR3`, `TR4`, `TR5` (32-bit).

---

## Etap 2 — Stan procesora, rejestry `EFLAGS`, `CR0`, `CR3` i `TR3`–`TR5`

- [ ] **2.1. Rozszerzenie `Cpu80386State.cs`**
  - [ ] Dodaj pola `public uint TR3 { get; set; }`, `public uint TR4 { get; set; }`, `public uint TR5 { get; set; }`.
  - [ ] Usuń twarde maskowanie `0x00037FD5u` z settera `EFLAGS` lub wprowadź pole `internal uint EflagsMask { get; set; } = 0x00037FD5u;` inicjalizowane przez model:
    - `I80386DX`: `0x00037FD5u` (RF, VM, NT, IOPL, OF, DF, IF, TF, SF, ZF, AF, PF, CF)
    - `I80486SX` / `I80486DX`: `0x00077FD5u` (+ bit 18 `AC` = `0x00040000u`)
    - `I80486DX2`: `0x00277FD5u` (+ bit 18 `AC` + bit 21 `ID` = `0x00200000u`)
  - [ ] Ustaw `public uint EFLAGS { get => _eflags; set => _eflags = (value & EflagsMask) | 2; }`.
  - [ ] Rozszerz `Reset(Cpu80386Model model = Cpu80386Model.I80386DX)` (zachowując bezparametrową metodę `Reset()` wywołującą `Reset(Cpu80386Model.I80386DX)` dla zgodności):
    - `EDX = ResetEdx(model)`
    - `TR3 = TR4 = TR5 = 0`
    - `CR0`: dla 386 = `0` (ET ustawia `Cpu80386.Reset()` gdy jest 387); dla 486 = `0x60000010u` (`CD=1`, `NW=1`, `ET=1` — zgodnie z Intel486 PRM 10.1; uwaga: sprawdzić w Etapie 9 czy BIOS Bochs bez problemu resetuje `CD`/`NW` lub czy wymaga uwagi).

- [ ] **2.2. Ujednolicenie maski `EFLAGS` w `POPFD`, `IRETD`, `SwitchTask`**
  - [ ] `Cpu80386.Execution.cs` (linia ~500, `case 0x9D` `POPF`/`POPFD`): zamień stałą `0x00037FD5u` na `State.EflagsMask`.
    - Zweryfikuj: `POPFD` w trybie rzeczywistym i chronionym pozwala przełączać bit `AC` (18) na 486 (oraz `ID` (21) na 486DX2) — na tym opiera się standardowa detekcja 386 vs 486 w BIOS/DOS/Windows/Linux!
    - Zweryfikuj wektorami: `VM` pozostaje bez zmian przez `POPFD` na obu modelach; `RF` pozostaje bez zmian na 80386, ale 32-bitowe `POPFD` może je zmienić na 80486. 16-bitowe `POPF` zachowuje `RF` na obu modelach. Uwzględnij tryb rzeczywisty i chroniony oraz kontrolę uprawnień; identyfikatory wektorów i wyniki wpisz do macierzy z punktu 8.0.
  - [ ] `Cpu80386.Interrupts.cs` (linia ~441, `IRET`/`IRETD`): zamień stałą `0x00037FD5u` na `State.EflagsMask`.
  - [ ] `Cpu80386.Tasks.cs` (linia ~51, `SwitchTask`): `State.EFLAGS = ...` automatycznie użyje `State.EflagsMask`.

- [ ] **2.3. Nowe bity `CR0` i walidacja (`Cpu80386.Extended.cs` — `WriteCr0`)**
  - [ ] Dla 386 zachowaj dokładnie obecną logikę (`0x8000000Fu`, bit `ET` zachowywany).
  - [ ] Dla 486 zaktualizuj `WriteCr0(uint value)`:
    - Sprawdź nielegalne kombinacje → rzuć `Cpu80386FaultException(13, ..., 0)` (`#GP(0)`):
      - `(value & 0x80000001u) == 0x80000000u` (`PG=1` przy `PE=0`)
      - `(value & 0x60000000u) == 0x20000000u` (`CD=0` przy `NW=1`, Intel486 PRM 2.5.1)
    - Zastosuj maskę zapisywalnych bitów 486: `0xE005002Fu` (`PG=31`, `CD=30`, `NW=29`, `AM=18`, `WP=16`, `NE=5`, `TS=3`, `EM=2`, `MP=1`, `PE=0`) oraz wymuś `ET=1` (`| 0x10u`).
    - Zaktualizuj `ProtectedModeEntryCplZero` tak samo jak dla 386.
    - Wywołaj `FlushTlb()`.

- [ ] **2.4. Nowe bity `CR3` (`PWT`, `PCD`)**
  - [ ] `Cpu80386.Extended.cs` (`MOV CR3, r32`): bity 3 (`PWT`, `0x08`) i 4 (`PCD`, `0x10`) zachowywane w `State.CR3`; stronicowanie już maskuje bazę katalogu przez `State.CR3 & 0xFFFFF000`.
  - [ ] `Cpu80386.Tasks.cs` (linia ~34): w `SwitchTask` sprawdzenie `if ((nextCr3 & 0xFFF) != 0)` zmień dla 486 na `if ((nextCr3 & (_is486 ? 0xFE7u : 0xFFFu)) != 0)` (lub wg specyfikacji TSS: bity `PWT`/`PCD` są legalne na 486).

- [ ] **2.5. Rejestry testowe `TR3`, `TR4`, `TR5` (`Cpu80386.Extended.cs`)**
  - [ ] W `case 0x0F24 or 0x0F26` (linie 65–71):
    - Dla 386: dozwolone tylko `index is 6 or 7` (bez zmian, inne dają `#UD`).
    - Dla 486: dozwolone `index is 3 or 4 or 5 or 6 or 7` (odczyt/zapis `State.TR3`..`State.TR7` przy CPL 0; inne indeksy nadal `#UD`).

---

## Etap 3 — Nowe instrukcje 80486 (`Cpu80386.I486.cs` + punkty zaczepienia)

Utwórz plik `src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.I486.cs` (`public sealed partial class Cpu80386`). Wszystkie poniższe instrukcje **muszą rzucać `#UD` (wektor 6) w trybie `I80386DX`**.

- [ ] **3.1. `BSWAP r32` (`0x0FC8`–`0x0FCF`)**
  - [ ] W `Cpu80386.Extended.cs`: dodaj `case >= 0x0FC8 and <= 0x0FCF:` → jeśli `!_is486`, rzuć `#UD`; inaczej wywołaj `ExecuteBswap(opcode, width)`.
  - [ ] Implementacja w `Cpu80386.I486.cs`:
    - Dla `width == 32`: `State.Gpr[reg] = BinaryPrimitives.ReverseEndianness(State.Gpr[reg]);` (`System.Buffers.Binary`).
    - Dla `width == 16` (prefiks rozmiaru operandu lub tryb 16-bit): zgodnie z rzeczywistym sprzętem 486 (undefined wg PRM, sprzęt wykonuje `bswap` na 32-bit i wpisuje dolne 16 bitów, tj. zeruje 16-bit rejestr: `WriteRegister(reg, 16, 0)` — udokumentuj w komentarzu).
    - Brak zmian w `EFLAGS`.
    - `LOCK` przed `BSWAP` → `#UD` (już obsłużone, bo `IsLockableMemoryOperation` zwróci `false`).

- [ ] **3.2. `XADD r/m8, r8` (`0x0FC0`) i `XADD r/m16/32, r16/32` (`0x0FC1`)**
  - [ ] W `Cpu80386.Extended.cs`: dodaj `case 0x0FC0 or 0x0FC1:` → jeśli `!_is486`, rzuć `#UD`; inaczej wywołaj `ExecuteXadd(ref decoder, opcode == 0x0FC0 ? 8 : width)`.
  - [ ] Implementacja w `Cpu80386.I486.cs`:
    - Zdekoduj `operand = decoder.DecodeModRm()`.
    - Odczytaj `dest = ReadOperand(operand, opWidth)` i `src = ReadRegister(operand.Reg, opWidth)`.
    - **Uwaga na atomowość błędów pamięci (fault-before-write):** przy operandzie pamięciowym najpierw zweryfikuj zapis (`CheckedAddress(..., write: true)`), oblicz `sum = Alu(0, dest, src, opWidth)` dopiero po upewnieniu się, że zapis do pamięci się powiedzie (albo zapisz `dest` do pamięci przed modyfikacją `src` i flag — w razie `#PF` przy zapisie rejestry i flagi muszą pozostać niezmienione!).
    - Kolejność bezpieczna przy `#PF`:
      1. Jeśli `!operand.IsRegister`, policz `addr = CheckedAddress(operand.Segment, operand.Offset, opWidth, write: true)` i odczytaj `dest = ReadLinear(addr, opWidth)`.
      2. Oblicz sumę bez psucia flag na wypadek `#PF` przy `WriteLinear`: najpierw wywołaj `WriteLinear(addr, opWidth, unchecked(dest + src) & WidthMask(opWidth))` (tu może polecieć `#PF`!), a dopiero potem ustaw flagi przez `Alu(0, dest, src, opWidth)` i wykonaj `WriteRegister(operand.Reg, opWidth, dest)`.
      3. Dla operandu rejestrowego (uwaga na przypadek `XADD EAX, EAX`!): zapamiętaj `dest` i `src`, wykonaj `sum = Alu(0, dest, src, opWidth)`, zapisz `WriteRegister(operand.Reg, opWidth, dest)` i `WriteRegister(operand.RegisterIndex, opWidth, sum)` (kolejność ważna: przy tym samym rejestrze `dest` jest nadpisywane sumą `dest + dest`!).
  - [ ] Zaktualizuj `IsLockableMemoryOperation` w `Cpu80386.Execution.cs`: dla `_is486` zezwól na `LOCK` z `0x0FC0` i `0x0FC1` (tylko gdy `(modRm >> 6) != 3`).

- [ ] **3.3. `CMPXCHG r/m8, r8` (`0x0FB0`) i `CMPXCHG r/m16/32, r16/32` (`0x0FB1`)**
  - [ ] W `Cpu80386.Extended.cs`: dodaj `case 0x0FB0 or 0x0FB1:` → jeśli `!_is486`, rzuć `#UD`; inaczej wywołaj `ExecuteCmpxchg(ref decoder, opcode == 0x0FB0 ? 8 : width)`.
  - [ ] Implementacja w `Cpu80386.I486.cs`:
    - Zdekoduj `operand = decoder.DecodeModRm()`.
    - `acc = ReadRegister(0, opWidth)` (`AL`/`AX`/`EAX`), `src = ReadRegister(operand.Reg, opWidth)`.
    - Odczytaj `dest` (dla pamięci: `addr = CheckedAddress(operand.Segment, operand.Offset, opWidth, write: true)` — na prawdziwym 486 `CMPXCHG` zawsze wykonuje cykl zapisu do pamięci, nawet gdy `acc != dest`, więc strona tylko do odczytu zawsze zgłasza `#PF`!).
    - Jeśli `acc == dest`: zapisz `src` do `operand` (dla pamięci przed zmianą flag, na wypadek `#PF`), potem ustaw flagi przez `Alu(7, acc, dest, opWidth)` (`ZF=1`).
    - Jeśli `acc != dest`: dla pamięci wykonaj `WriteLinear(addr, opWidth, dest)` (walidacja zapisu / dirty bit), ustaw flagi przez `Alu(7, acc, dest, opWidth)` (`ZF=0`), zapisz `WriteRegister(0, opWidth, dest)`.
    - **Uwaga na przypadek `CMPXCHG EAX, r` lub `CMPXCHG r, EAX`:** `acc` i `src` odczytane przed modyfikacją gwarantują poprawność.
  - [ ] Zaktualizuj `IsLockableMemoryOperation` w `Cpu80386.Execution.cs`: dla `_is486` zezwól na `LOCK` z `0x0FB0` i `0x0FB1` (tylko gdy `(modRm >> 6) != 3`).

- [ ] **3.4. `INVD` (`0x0F08`) i `WBINVD` (`0x0F09`)**
  - [ ] W `Cpu80386.Extended.cs`: dodaj `case 0x0F08 or 0x0F09:` → jeśli `!_is486`, rzuć `#UD`.
  - [ ] Sprawdź uprawnienia: `if ((State.CR0 & 1) != 0) RequireRingZero();` (w V86 `CurrentPrivilegeLevel == 3`, więc również rzuci `#GP(0)`!).
  - [ ] Ponieważ emulator nie modeluje spójności bufora L1 w pamięci RAM, instrukcje po weryfikacji uprawnień kończą się poprawnie (no-op + koszt cykli).
  - [ ] `LOCK` przed `INVD`/`WBINVD` → `#UD`.

- [ ] **3.5. `INVLPG m` (`0x0F01 /7`)**
  - [ ] W `Cpu80386.Descriptors.cs` (`ExecuteSystemGroup01`): dodaj `case 7:` → jeśli `!_is486`, rzuć `#UD`.
  - [ ] Sprawdź uprawnienia: `if ((State.CR0 & 1) != 0) RequireRingZero();` (w V86 → `#GP(0)`).
  - [ ] Sprawdź operand: `if (operand.IsRegister) throw new Cpu80386FaultException(6, "INVLPG wymaga operandu pamięciowego.");` (`#UD`).
  - [ ] Wyznacz adres liniowy **bez odczytu pamięci i bez sprawdzania limitu/strony** (Intel486 PRM: `INVLPG` dla niemapowanego adresu jest no-opem i nie generuje `#PF`):
    - `var linear = unchecked(SegmentCache(operand.Segment).Base + operand.Offset);`
    - Wywołaj `InvalidateTlbPage(linear)`.
  - [ ] W `Cpu80386.cs` (przy `FlushTlb()`): dodaj metodę:
    ```csharp
    private void InvalidateTlbPage(uint linearAddress)
    {
        var linearPage = linearAddress >> 12;
        var slot = (int)(linearPage & (TlbEntries - 1));
        if (_tlb[slot].Generation == _tlbGeneration && _tlb[slot].LinearPage == linearPage)
            _tlb[slot] = default;
    }
    ```

- [ ] **3.6. `CPUID` (`0x0FA2`) — dla wariantów z `SupportsCpuid` (`I80486DX2`)**
  - [ ] W `Cpu80386.Extended.cs`: dodaj `case 0x0FA2:` → jeśli `!_supportsCpuid`, rzuć `#UD`.
  - [ ] Implementacja w `Cpu80386.I486.cs`:
    - `EAX == 0`: `EAX = 1`, `EBX = 0x756E6547u` (`"Genu"`), `EDX = 0x49656E69u` (`"ineI"`), `ECX = 0x6C65746Eu` (`"ntel"`).
    - `EAX >= 1` (Intel486 zwraca liść 1 dla wartości >= 1):
      - `EAX = ResetEdx(Model)` (np. `0x00000430u`: Family=4, Model=3, Stepping=0)
      - `EBX = 0`, `ECX = 0`
      - `EDX = (_coprocessor is not null || HasIntegratedFpu) ? 1u : 0u` (bit 0 = FPU on-chip).
  - [ ] `LOCK` przed `CPUID` → `#UD`.

---

## Etap 4 — Stronicowanie `CR0.WP` i Alignment Check `#AC` (wektor 17)

- [ ] **4.1. Wymuszenie `CR0.WP` w `Cpu80386.Paging.cs`**
  - [ ] W `TranslateLinearAddress(uint linearAddress, bool write = false, bool supervisor = false)`:
    - Wyznacz `var writeProtect = !user && write && (State.CR0 & 0x10000u) != 0;`.
    - W ścieżce trafienia TLB (linia ~16):
      `if (user && !cached.UserAccessible || write && (user || writeProtect) && !cached.Writable)` → rzuć `PageFault(linearAddress, present: true, write, user)`.
    - W ścieżce przejścia po tablicach stron (linia ~43):
      `if (user && !userAccessible || write && (user || writeProtect) && !writable)` → ustaw bit `A` (0x20) i rzuć `PageFault(linearAddress, present: true, write, user)`.
    - **Weryfikacja:** na 386 `CR0.WP` jest zawsze 0 (maskowane przez `WriteCr0`), więc zachowanie 386 jest identyczne w 100%, a przy wyłączonym stronicowaniu (`(int)State.CR0 >= 0`) `TranslateLinearAddress` w ogóle nie jest wywoływane.

- [ ] **4.2. Obsługa błędu wyrównania `#AC` (Exception Vector 17, error code 0)**
  - [ ] Sprawdź w `Cpu80386.Interrupts.cs` metodę `DeliverProtectedFault` (oraz miejsca sprawdzające, które wektory odkładają kod błędu na stos):
    - Upewnij się, że wektor `17` (`#AC`) jest traktowany jako wyjątek **z kodem błędu** (`hasErrorCode: true`, `errorCode = 0`), obok wektorów `8, 10, 11, 12, 13, 14`!
  - [ ] Zdefiniuj warunek aktywności Alignment Check:
    - `private bool AlignmentCheckEnabled => _is486 && ((State.CR0 & State.RawEflags & 0x40000u) != 0) && CurrentPrivilegeLevel == 3;`
    - *(Wskazówka wydajnościowa: `(State.CR0 & 0x40000u) != 0` jest niemal zawsze `false`; samo `_is486 && (State.CR0 & 0x40000u) != 0` natychmiast odrzuca 99,9% operacji bez sprawdzania CPL).*
  - [ ] Dodaj metodę pomocniczą `CheckAlignment(uint linearAddress, int widthBytes)`:
    - `widthBytes == 2`: błąd gdy `(linearAddress & 1u) != 0`
    - `widthBytes == 4`: błąd gdy `(linearAddress & 3u) != 0`
    - `widthBytes >= 8`: błąd gdy `(linearAddress & 7u) != 0` (dla 64-bit/80-bit operandów FPU)
    - Dla 48-bitowego wskaźnika far (`LES/LDS/LFS/LGS/LSS` z operandem 32-bit): sprawdzane jest wyrównanie offsetu (4 bajty) oraz selektora (2 bajty) — tj. `(linearAddress & 3u) != 0` wystarczy, bo `linear + 4` ma to samo wyrównanie mod 2.
  - [ ] Podepnij sprawdzenie wyrównania w:
    - `Cpu80386.Operands.cs`: w `CheckedAddress` i `TryCheckedAddress` (tylko dla zwykłych dostępów operandów; **NIE** dla `SystemLinearBus`, nie dla deskryptorów, nie dla tablic stron, nie dla `INVLPG`/`LEA`).
    - Uwaga na `SGDT/SIDT/LGDT/LIDT`: `CheckedAddress(..., 48)` — na 486 dla `LGDT/LIDT` wymaga CPL 0 (więc `#AC` i tak nie zajdzie), natomiast dla `SGDT/SIDT` w ring 3 wyrównanie sprawdzane jest do granicy 2 bajtów (limit = 16 bitów) / 4 bajtów (base = 32 bity); dla `width == 48` sprawdź `(linear & 1) != 0` lub wyrównanie 2-bajtowe/4-bajtowe zgodnie z Intel486 PRM Table 9-5.
    - `Cpu80386.Coprocessor.cs`: w `ICoprocessorHost.LinearAddress` sprawdź wyrównanie (jeśli `AlignmentCheckEnabled`) zależnie od szerokości operandu FPU lub przynajmniej dla dostępów 16/32/64-bit.
  - [ ] Zweryfikuj, że na `CPL 0`, `CPL 1`, `CPL 2` wyjątek `#AC` **nigdy** nie jest zgłaszany, natomiast w trybie `V86` (`CPL == 3`) **jest** zgłaszany, gdy `CR0.AM == 1` i `EFLAGS.AC == 1`.

---

## Etap 5 — Zintegrowane FPU (486DX) i natywny tryb błędów `CR0.NE` (`#MF`, wektor 16)

- [ ] **5.1. Analiza i rozdzielenie ścieżki błędów FPU (`CR0.NE == 0` vs `CR0.NE == 1`)**
  - [ ] Przejrzyj `src/Emulation/WpfApp4.Emu.Cpu.I8086/Fpu/Fpu8087.cs`, `Fpu80387.cs`, `ICoprocessor8087.cs` oraz `src/Emulation/WpfApp4.Emu.Machines.Pc/AtBus.cs` (linie 241–245, 376–377).
  - [ ] Zauważ obecny mechanizm: `Fpu8087.UnmaskedErrorRaised` wywołuje w `AtBus` bezpośrednio `InterruptController.RequestIrq(13)`.
  - [ ] W `Cpu80386.Coprocessor.cs`:
    - Dodaj pole `private bool _pendingNativeFpuError;` (resetowane w `Reset()` i w `Restore()`).
    - Zasubskrybuj `_coprocessor.UnmaskedErrorRaised` (pamiętaj o odpięciu poprzedniego `_coprocessor` przy ponownym `AttachCoprocessor`!).
    - Gdy `UnmaskedErrorRaised` się odpali i `_is486 && (State.CR0 & 0x20u) != 0` (`NE=1`): ustaw `_pendingNativeFpuError = true`.
    - W `AtBus.cs`: w handlerze `fpu.UnmaskedErrorRaised` zgłaszaj `IRQ13` **tylko wtedy**, gdy CPU nie jest 486 z `CR0.NE == 1` (np. właściwość `Cpu80386.NativeFpuErrorsEnabled => _is486 && (State.CR0 & 0x20u) != 0` lub opcjonalny interfejs/właściwość w `AtBus`).
  - [ ] Zgłaszanie `#MF` (wektor 16, bez kodu błędu) na 486 przy `CR0.NE == 1`:
    - W `ExecuteCoprocessor` (`Cpu80386.Coprocessor.cs`): przed wykonaniem instrukcji **czekającej** (tj. każdej ESC oprócz instrukcji bez oczekiwania: `FNINIT` `DB E3`, `FNCLEX` `DB E2`, `FNSTSW` `DF E0` / `DD /7`, `FNSTCW` `D9 /7`, `FNSTENV` `D9 /6`, `FNSAVE` `DD /6`):
      - Jeśli `_pendingNativeFpuError && NativeFpuErrorsEnabled`: wyczyść `_pendingNativeFpuError = false` (lub sprawdź `ES` bit w Status Word FPU) i rzuć `new Cpu80386FaultException(16, "Błąd arytmetyczny koprocesora (#MF).")`.
    - W `case 0x9B` (`WAIT`/`FWAIT`, `Cpu80386.Execution.cs:481`):
      - Po sprawdzeniu `CR0.MP && CR0.TS`, jeśli `_pendingNativeFpuError && NativeFpuErrorsEnabled`: wyczyść flagę i zwróć `SetPendingFault(16, "Błąd arytmetyczny koprocesora (#MF).")`.
    - Przy `FNINIT` / `FNCLEX`: wyczyść `_pendingNativeFpuError = false`.

- [ ] **5.2. `CR0.ET` na 486**
  - [ ] W `Cpu80386.Reset()` i `Cpu80386.AttachCoprocessor(...)`: dla `_is486` bit `CR0.ET` (`0x10`) jest **zawsze 1** (niezależnie od tego czy podpięto `_coprocessor` — Intel486 PRM 2.5.1).

---

## Etap 6 — Taktowanie 80486 (`Cpu80386.Cycles.cs`) i migawki (`Cpu80386.Snapshot.cs`)

- [ ] **6.1. Tablica cykli 80486 (`Cpu80386.Cycles.cs`)**
  - [ ] Dodaj `private static readonly byte[] BaseOpcodeCycles486 = CreateBaseOpcodeCycles486();` opartą na Intel486 PRM (potok 1-cyklowy dla prostych ALU/MOV/INC/DEC/PUSH reg/POP reg, `NOP` = 1, `Jcc` = 1 / 3 przy skoku, `CALL near` = 3, `RET near` = 5, `IRET` = 15, string ops `MOVS`/`STOS` = 5–7 itd.).
  - [ ] Dodaj pole `private readonly byte[] _baseOpcodeCycles;` inicjalizowane w konstruktorze (`_is486 ? BaseOpcodeCycles486 : BaseOpcodeCycles`) — brak dodatkowego `if` w gorącej ścieżce dla opkodów `< 0x100`!
  - [ ] W `InstructionCycles(in Cpu80386Decoder decoder)` dodaj czasy dla nowych opkodów 486:
    - `0x0FC8..0x0FCF` (`BSWAP`): `1`
    - `0x0FC0..0x0FC1` (`XADD`): `3` (reg) / `4` (mem)
    - `0x0FB0..0x0FB1` (`CMPXCHG`): `6`
    - `0x0F08` (`INVD`): `15`
    - `0x0F09` (`WBINVD`): `5`
    - `0x0F01 /7` (`INVLPG`): `12`
    - `0x0FA2` (`CPUID`): `14`

- [ ] **6.2. Migawki stanu (`Cpu80386.Snapshot.cs`)**
  - [ ] Rozszerz `CpuSnapshotState` o opcjonalne pola z wartościami domyślnymi (pełna wsteczna kompatybilność z istniejącymi migawkami 386 v1!):
    - `Cpu80386Model Model = Cpu80386Model.I80386DX`
    - `bool PendingNativeFpuError = false`
  - [ ] W `Restore(CpuSnapshot snapshot)`:
    - Sprawdź zgodność `snapshot.CpuName == Name` (lub `restored.Model == Model`), przywróć `State.EflagsMask` dla bieżącego `Model` oraz `_pendingNativeFpuError = restored.PendingNativeFpuError`.
    - Upewnij się, że `TR3`, `TR4`, `TR5` w `Cpu80386State` są serializowane i deserializowane poprawnie.

---

## Etap 7 — Integracja z maszyną PC, warstwą kart, mapperem, modułem PC i lokalizacją

- [ ] **7.1. `Pc386Machine.cs` (`src/Emulation/WpfApp4.Emu.Machines.Pc/Pc386Machine.cs`)**
  - [ ] Rozszerz walidację `profile.Cpu` w `Pc386Machine.Create(...)`, aby akceptowała: `"80386"`, `"80486"`, `"80486sx"`, `"80486dx"`, `"80486dx2"` (case-insensitive).
  - [ ] Zmapuj `profile.Cpu` na `Cpu80386Model` (np. `"80486"` / `"80486dx"` → `I80486DX`, `"80486sx"` → `I80486SX`, `"80486dx2"` → `I80486DX2`, `"80386"` → `I80386DX`).
  - [ ] Przekaż `model` do `new Cpu80386(bus, bus, model)`.
  - [ ] Dla modeli z `HasIntegratedFpu` (`I80486DX`, `I80486DX2`):
    - Automatycznie podłącz `Fpu80387` i ustaw `bus.Cmos.SetCoprocessorInstalled(true)` nawet jeśli kafelek `coprocessor` nie jest dodany ręcznie (bo 486DX ma FPU wbudowane w układ!).
    - Dla `I80486SX`: FPU tylko gdy `hardware.Coprocessor` jest `true` (jak w 386).

- [ ] **7.2. Nazewnictwo koprocesora (`src/Emulation/WpfApp4.Emu.Abstractions/Configuration/CoprocessorNaming.cs`)**
  - [ ] Zaktualizuj `CoprocessorNaming.For(string cpu)`:
    - `"80286" => "80287"`
    - `"80386" => "80387"`
    - `"80486sx" => "80487SX"`
    - `"80486" or "80486dx" or "80486dx2" => "487 (wbudowany)"` (lub spójnie z UI: `"80487"`).
  - [ ] Zaktualizuj `ProcessorName(string cpu)` jeśli potrzeba czytelnych nazw (np. `"80486dx" => "Intel 80486DX"`, `"80486sx" => "Intel 80486SX"`, `"80486dx2" => "Intel 80486DX2"`).

- [ ] **7.3. Płyta, karty, katalog i presety (`WpfApp4.Emu.Machines.Pc.Configuration`)**
  - [ ] `PcBoards.cs`:
    - Dodaj stałą `public const string Generic486Key = "generic-pc-486";`.
    - Dodaj `BoardSpec Generic486`:
      - 8 gniazd `SlotBus.Isa16`
      - RAM: `[4096, 8192, 16384, 32768, 65536]`, domyślnie `16384` (16 MiB)
      - Zegary: `[25000000, 33000000, 50000000, 66000000]`, domyślnie `33000000L` (33 MHz)
      - Parametry:
        - `cpu`: `[new("80486dx", "Pc_Opt_Cpu80486Dx"), new("80486sx", "Pc_Opt_Cpu80486Sx"), new("80486dx2", "Pc_Opt_Cpu80486Dx2")]`, domyślnie `"80486dx"`
        - `bios`: ten sam katalog/plik co 386 (`new("ibm-pc-386", "BIOS-bochs-legacy.bin", 65536)`)
      - `Onboard`: `["coprocessor", "ps2mouse", "virtmouse"]`
    - Dodaj `Generic486Key` do list: `IsaBoards`, `AtAndGenericBoards`, `All`.
  - [ ] `PcCards.cs`:
    - Sprawdź każde wystąpienie `Generic386Key` w `PcCards.cs` (linie 66, 239 itd.) i dodaj obok `Generic486Key` (aby `ne2000`, `ps2mouse`, `fdc-hdc-at`, VGA, SB itd. były dostępne na płycie 486).
  - [ ] `PcCatalogs.cs`:
    - Dodaj `Generic486` do katalogu `Pc386` (lub dodaj `Pc486` i dołącz w `PcCatalogs.All` oraz `PcModuleConfigurations.BuildCatalog()`).
  - [ ] `Presets/generic-pc-486.json`:
    - Utwórz preset wzorowany na `generic-pc-386.json` z `"id": "generic-pc-486"`, `"boardKey": "generic-pc-486"`, `"ramKb": 16384`, `"clockHz": 33000000`, `fdc-hdc-at`, `vga`, `multiio`, `sb`, `ne2000`, `virtmouse`.
    - Upewnij się, że plik JSON jest dołączony jako `EmbeddedResource` w `WpfApp4.Emu.Machines.Pc.Configuration.csproj` (jeśli używany jest wildcard `Presets\*.json`, zweryfikuj, że `PcPresets.All` go wczytuje).

- [ ] **7.4. Mapper i profile bazowe (`WpfApp4.Emu.Machines.Pc.Mapping`)**
  - [ ] `PcHardwareMapper.cs`:
    - W `Map(...)` (linia ~89) rozszerz ramię `"80386"` na `"80386" or "80486" or "80486sx" or "80486dx" or "80486dx2"`.
    - Zweryfikuj `Gaps(...)` dla płyty `Generic486Key` — czy żadne karty nie zgłaszają fałszywych luk (np. porównać z `Generic386Key`).
  - [ ] `PcModuleConfigurations.cs`:
    - Dodaj bazowy profil `pc486-vga` (`"Generic PC 486 · VGA"`) w `BuildBasic()`, analogicznie do `pc386-vga`.
    - Dołącz płyty 486 w `BuildCatalog()`.

- [ ] **7.5. Moduł PC (`src/Modules/WpfApp4.Modules.Pc/Services/PcEmulatorSession.cs`)**
  - [ ] Zaktualizuj `Runs386` (lub wprowadź `Runs386Or486` / `Runs486`) i `RunsAt` (linie 163–187), aby rozpoznawały procesory `"80486"`, `"80486sx"`, `"80486dx"`, `"80486dx2"`.
  - [ ] Zaktualizuj `CpuArchitecture` (linia ~163), aby zwracało `"Intel 80486DX"` / `"Intel 80486SX"` / `"Intel 80486DX2"` zgodnie z aktywną konfiguracją.
  - [ ] W tworzeniu `MachineProfile` (linia ~1065): przekazuj dokładny identyfikator CPU z `mapping.Cpu` (zamiast binarnego `mapping.Cpu == "80386" ? "80386" : ...`).

- [ ] **7.6. Lokalizacja (`src/WpfApp4/Resources/Strings.resx` i `Strings.pl.resx`)**
  - [ ] Dodaj klucze w obu plikach `.resx` (obok `Pc_Opt_Cpu80386`, linia ~2325):
    - `Pc_Opt_Cpu80486Dx`: EN `"Intel 80486DX, integrated FPU"` / PL `"Intel 80486DX, wbudowane FPU"`
    - `Pc_Opt_Cpu80486Sx`: EN `"Intel 80486SX, no FPU"` / PL `"Intel 80486SX, bez FPU"`
    - `Pc_Opt_Cpu80486Dx2`: EN `"Intel 80486DX2, integrated FPU + CPUID"` / PL `"Intel 80486DX2, wbudowane FPU + CPUID"`

---

## Etap 8 — Testy jednostkowe, integracyjne i wydajnościowe

Utwórz dedykowany projekt testowy `tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests/` (odwołujący się do wspólnego projektu produkcyjnego 386/486); testy regresji 80386 pozostają w `tests/Emulation/WpfApp4.Emu.Cpu.I80386.Tests/`:

**Wymóg wektorów dla każdego elementu planu:** każdy element implementacji musi mieć dedykowane przypadki wektorowe 80486 w oddzielnym projekcie testowym CPU; większy fragment dodatkowo wymaga uruchomienia wektorów 80386 jako regresji. Testy jednostkowe ręcznie zapisane nie zastępują testów wektorowych. Obecny `SingleStep80386Tests`/`Moo386Reader` obsługuje korpus 80386EX (`386E`) wskazany przez `WPFAPP_SST386`; nie wolno uznać go za pokrycie instrukcji ani różnic 80486.

- [ ] **8.0. Korpusy wektorowe 80386 i 80486**
  - **Stan rozpoznania (2026-12-06, ponownie sprawdzone):** obecny repozytoryjny runner obsługuje zewnętrzny korpus 80386EX (`386E`); publiczne [SingleStepTests/80386](https://github.com/SingleStepTests/80386) opisuje sprzętowe wektory z Intel 80386EX. Sprawdzono również publiczny [projekt CPU z486](https://github.com/nand2mario/z486): jego [skrypt przygotowania testów](https://github.com/nand2mario/z486/blob/main/tests/prepare.sh) pobiera SingleStepTests/80386 dla trybu rzeczywistego i SingleStepTests_80386_protected dla trybu chronionego; [README](https://github.com/nand2mario/z486#build-and-test) potwierdza te źródła. Harness 486 ani liczba jego przypadków nie zmieniają pochodzenia tych danych: pierwsze pochodzą z 80386EX, a drugie są referencją 86Box, więc żadne nie potwierdza różnic sprzętowego 80486. Nie znaleziono korpusu wektorów zebranych z 80486. Znaleziony [zestaw x86-64](https://huggingface.co/datasets/BinPrey/x86-instruction-test-vectors) dotyczy współczesnych procesorów i również nie jest takim dowodem. Do czasu wskazania lub pozyskania wiarygodnego źródła wektory 80486 pozostają kryterium otwartym i nie wolno deklarować zgodności wektorowej 486.
  - [ ] Ustal źródło, wersję/rewizję, licencję i sposób pobrania korpusu wektorów 80486; dane binarne pozostają poza repozytorium, z krótką instrukcją konfiguracji środowiska.
  - [ ] Dodaj oddzielny runner wektorów 80486 w `tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests`, nie zmieniając semantyki runnera 80386. Runner musi sprawdzać rejestry, flagi, pamięć, wyjątek i kod błędu tam, gdzie korpus je definiuje.
  - [ ] Dodaj macierz śledzenia wektorów (plik w projekcie testowym lub w `docs/emulation`): każdy podpunkt implementacyjny planu → identyfikatory wektorów → wynik. Dla przypadków, których korpus nie obejmuje (np. integracja maszyny PC), wskaż wprost brak wektora CPU i odrębny test integracyjny; nie licz testu integracyjnego jako wektora CPU.
  - [ ] Raport uruchomienia ma podawać źródło i rewizję korpusu, liczbę wykonanych/zaliczonych/niezaliczonych/pominiętych wektorów oraz uzasadnienie każdego pominięcia. Nie wyłączaj ani nie zmieniaj wektorów po to, by ukryć rozbieżność; udokumentuj wyjątki errat i przypadki nieobsługiwane.
  - [ ] Nie pomijaj cicho braku korpusu w wymaganej weryfikacji przed zakończeniem etapu; wynik lokalny bez korpusu może być użyty do iteracji, ale nie spełnia kryterium zgodności.
  - [ ] Dla każdego elementu planu dodaj i uruchom dedykowane przypadki wektorowe 80486 w `WpfApp4.Emu.Cpu.I80486.Tests`; po każdym większym fragmencie uruchom też `WpfApp4.Emu.Cpu.I80386.Tests` z wektorami 80386 jako regresję. Zachowaj istniejące wyłączenia errat i unieważnionych wektorów z uzasadnieniem.
  - [ ] Jeśli nie da się pozyskać wiarygodnego korpusu 80486, zatrzymaj deklarację zgodności wektorowej jako nierozstrzygniętą i opisz blokadę/alternatywę w dokumentacji; nie przedstawiaj testów jednostkowych jako równoważnych wektorom sprzętowym.

  **Macierz śledzenia (stan korpusu: brak; 2026-12-06):**

  | Zakres planu | Testy jednostkowe/specyfikacyjne w projekcie 80486 | Wektory 80486 / identyfikatory / wynik |
  |---|---|---|
  | 2.1–2.5 — model, EFLAGS/CR0/CR3, TR3–TR5 | `Cpu80486ModelTests`, `Cpu80486ControlTests` | Brak wiarygodnego korpusu; brak ID; nierozstrzygnięte |
  | 3.1–3.5 — instrukcje i `CPUID` | `Cpu80486InstructionTests` | Brak wiarygodnego korpusu; brak ID; nierozstrzygnięte |
  | 4.1–4.3 — `CR0.WP`, `INVLPG`, `#AC` | `Cpu80486PagingAndAlignmentTests` | Brak wiarygodnego korpusu; brak ID; nierozstrzygnięte |
  | 5.1–5.3 — FPU zintegrowane, `#MF`, `#AC` FPU | `Cpu80486FpuAlignmentTests`, `Cpu80486FpuNativeErrorTests` | Brak wiarygodnego korpusu; brak ID; nierozstrzygnięte |
  | 6.1–6.2 — cykle i migawki | `Cpu80486CycleTests`, `Cpu80486SnapshotTests`, `Cpu80486PerformanceTests` | Brak wiarygodnego korpusu; brak ID; nierozstrzygnięte |
  | 7.1–7.5 — konfiguracja i integracja PC | dedykowane testy projektów Configuration, Mapping, Machines.Pc i Modules.Pc | Wektory CPU nie stosują się do integracji płyty; wymagane pozostają testy projektów integracyjnych |

- [ ] **8.1. `Cpu80486InstructionTests.cs`**
  - [ ] `BSWAP`: zamiana bajtów dla wszystkich 8 rejestrów (`EAX`..`EDI`), brak wpływu na flagi, zachowanie 16-bit (`66 0F C8`), `#UD` z prefiksem `LOCK`, `#UD` na `I80386DX`.
  - [ ] `XADD`: warianty 8-bit (`0F C0`), 16-bit i 32-bit (`0F C1`), rejestr-rejestr, ten sam rejestr (`XADD EAX, EAX`), pamięć-rejestr, wszystkie flagi (`CF, PF, AF, ZF, SF, OF`), poprawność `LOCK XADD [mem], reg`, `#UD` dla `LOCK XADD reg, reg`, `#UD` na `I80386DX`, brak korupcji rejestrów/flag przy `#PF` na zapisie.
  - [ ] `CMPXCHG`: warianty 8-bit (`0F B0`), 16-bit i 32-bit (`0F B1`), przypadek równy (`ZF=1`, zapis `src -> dest`) i różny (`ZF=0`, zapis `dest -> AL/AX/EAX`), flagi (`CF, PF, AF, ZF, SF, OF`), `LOCK CMPXCHG [mem], reg`, `#PF` na stronie read-only nawet gdy `acc != dest`, `#UD` na `I80386DX`.
  - [ ] `INVD` (`0F 08`) i `WBINVD` (`0F 09`): sukces w trybie rzeczywistym i CPL 0, `#GP(0)` w CPL 3 i w trybie V86, `#UD` z `LOCK`, `#UD` na `I80386DX`.
  - [ ] `INVLPG` (`0F 01 /7`): sukces w trybie rzeczywistym i CPL 0, `#GP(0)` w CPL 3 i V86, `#UD` dla operandu rejestrowego (`mod=11`), `#UD` z `LOCK`, `#UD` na `I80386DX`.
  - [ ] `CPUID` (`0F A2`): `#UD` na `I80386DX`, `I80486SX`, `I80486DX`; na `I80486DX2` liść 0 zwraca `"GenuineIntel"` i `EAX=1`, liść 1 zwraca Family 4 i `EDX` z bitem FPU=1.

- [ ] **8.2. `Cpu80486ControlAndFlagsTests.cs`**
  - [ ] Wartość `EDX` po `Reset()` dla `I80386DX`, `I80486SX`, `I80486DX`, `I80486DX2`.
  - [ ] Wartość `CR0` po `Reset()` (`ET=1`, `CD=1`, `NW=1` dla 486).
  - [ ] Zapis do `CR0`: akceptacja `WP`, `AM`, `NE`, `CD`, `NW`; utrzymanie `ET=1`; `#GP(0)` dla `CD=0 && NW=1`; `#GP(0)` dla `PG=1 && PE=0`.
  - [ ] Klasyczny test detekcji 386 vs 486: próba przełączenia bitu 18 (`AC`) w `EFLAGS` przez `PUSHFD`/`POPFD` — zostaje `0` na `I80386DX`, przełącza się na `I80486SX/DX/DX2`.
  - [x] Testy jednostkowe `POPFD` potwierdzają modelowe zachowanie `RF`, niezmienność `VM` oraz zachowanie flag powyżej bitu 15 dla 16-bitowego `POPF` (`Cpu80486ControlTests`). **Wektory sprzętowe dla tych przypadków nadal wymagają korpusu 80486 z punktu 8.0.**
  - [ ] Test detekcji `CPUID`: próba przełączenia bitu 21 (`ID`) w `EFLAGS` — zostaje `0` na `I80386DX`/`I80486SX`/`I80486DX`, przełącza się na `I80486DX2`.
  - [ ] `CR3` z ustawionymi bitami `PWT` (3) i `PCD` (4): zachowane przy `MOV CR3` i akceptowane przy przełączeniu zadania `SwitchTask`.
  - [ ] `TR3`, `TR4`, `TR5`: odczyt i zapis `MOV TRn, r32` / `MOV r32, TRn` na 486 w CPL 0; `#GP(0)` w CPL 3; `#UD` na `I80386DX`.

- [ ] **8.3. `Cpu80486PagingAndAlignmentTests.cs`**
  - [ ] `CR0.WP = 0`: zapis w CPL 0 na stronę read-only (`R/W=0`) przechodzi.
  - [ ] `CR0.WP = 1`: zapis w CPL 0 na stronę read-only (`R/W=0`) zgłasza `#PF` (wektor 14, `errorCode = 3` — `P=1, W=1, U=0`) zarówno przy miss, jak i przy trafieniu TLB!
  - [ ] `INVLPG`: modyfikacja PTE w RAM bez przeładowania `CR3` → przed `INVLPG` tłumaczenie zwraca stary adres fizyczny z TLB; po `INVLPG [addr]` tłumaczenie zwraca nowy adres fizyczny (inne strony w TLB pozostają nienaruszone); `INVLPG` na niemapowanej stronie **nie** zgłasza `#PF`.
  - [ ] `#AC` (wektor 17):
    - `CR0.AM=1`, `EFLAGS.AC=1`, `CPL=3`: nieparzysty odczyt/zapis 16-bit oraz niewyrównany do 4 bajtów 32-bit zgłaszają wektor `17` z kodem błędu `0` na stosie!
    - Wyrównane dostępy (8-bit dowolny, 16-bit parzysty, 32-bit mod 4 == 0) nie zgłaszają `#AC`.
    - `CPL=0` (oraz `CPL=1/2`): brak `#AC` mimo `AM=1, AC=1`.
    - Tryb `V86` (`CPL=3`): `#AC` jest zgłaszane gdy `AM=1, AC=1`.
    - `CR0.AM=0` lub `EFLAGS.AC=0`: brak `#AC`.
    - [x] Dostępy FPU sprawdzają wyrównanie wynikające z typu operandu: `FLDCW` (word, 2 bajty), real32/int32 (4), real64/ext80/quadword (8), a `FLDENV/FSTENV/FRSTOR/FSAVE` według rozmiaru operandu (2 lub 4). W szczególności word-aligned adres FPU nie może być błędnie traktowany jako dostęp wymagający wyrównania do 8 bajtów. Testy: `Cpu80486FpuAlignmentTests`.

- [ ] **8.4. `Cpu80486FpuNativeErrorTests.cs`**
  - [ ] `I80486DX` z `CR0.NE = 1`: nieodmaskowane dzielenie przez zero w FPU nie zgłasza `IRQ13`, a następna czekająca instrukcja FPU lub `FWAIT` (`0x9B`) zgłasza wektor `16` (`#MF`, bez kodu błędu).
  - [ ] `I80486DX` z `CR0.NE = 1`: instrukcje bez oczekiwania (`FNSTSW AX`, `FNCLEX`, `FNINIT`) **nie** zgłaszają `#MF`; `FNCLEX` czyści oczekujący błąd.
  - [ ] `I80486DX` z `CR0.NE = 0`: nieodmaskowany błąd FPU nadal zgłasza `IRQ13` przez `AtBus` (zgodność z AT/DOS).
  - [ ] `I80486SX` bez koprocesora: przy `CR0.EM=1` instrukcja ESC zgłasza `#NM` (wektor 7).

- [ ] **8.5. `Cpu80486SnapshotTests.cs` i `Cpu80486PerformanceTests.cs`**
  - [ ] Snapshot round-trip dla `I80486DX` (zachowuje `Model`, `EFLAGS.AC`, `CR0` z `WP/AM/NE/CD/NW`, `TR3`–`TR5`, `_pendingNativeFpuError`) oraz wczytanie starej migawki 386 bez nowych pól.
  - [ ] `Cpu80486PerformanceTests`: analogiczny do `Cpu80386PerformanceTests` (pętla ALU + `BSWAP`, 4M kroków, `Release`), asercja `Assert.Equal(0, allocated)`.
  - [ ] Porównaj wynik `Cpu80386PerformanceTests` po zmianach z punktem odniesienia z punktu 1.1 (brak regresji!). Dodaj komentarze `// perf-reviewed YYYY-MM-DD: ...` w `Cpu80386.I486.cs` i zmienionych ścieżkach gorących.
  - [ ] Wektorami 80386 potwierdź zachowanie istniejącego modelu po zmianach wspólnych; wektorami 80486 potwierdź instrukcje i stan modelu 486. Jeśli korpus 80486 nie jest dostępny, etap nie spełnia kryterium wektorowej zgodności.

- [ ] **8.6. Testy konfiguracji, mappera i maszyny PC**
  - [ ] `tests/Emulation/WpfApp4.Emu.Machines.Pc.Configuration.Tests` & `Pc.Mapping.Tests`:
    - Walidacja płyty `generic-pc-486`, presetu `generic-pc-486.json` oraz profilu bazowego `pc486-vga`.
    - `PcStartCheck.Run(...)` zwraca `CanStart == true` i `Gaps.Count == 0`.
  - [ ] `tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests`:
    - Test `Pc386Machine.Create` dla `80486dx` / `80486sx` / `80486dx2` z testowym BIOS-em (sprawdzenie `Cpu.Name`, podpiętego FPU w DX, przełączenia `EFLAGS.AC`).
    - Opcjonalny test z lokalnym BIOS-em Bochs (pomijany gdy brak ROM-u, jak istniejące testy w `Pc386MachineTests`): boot `generic-pc-486` do komunikatu POST / FreeDOS.

---

## Etap 9 — Dokumentacja, checklista emulacji i końcowa weryfikacja

- [ ] **9.1. Synchronizacja dokumentacji emulacji (`AGENTS.md` — Emulation Docs Sync)**
  - [ ] Zaktualizuj `docs/emulation/machine-capabilities-checklist.json` (dodaj `"pc486-vga"` do `models` maszyny `pc` oraz wpis w `platformSpecificTodo` opisujący zakres 486 i ewentualne braki).
  - [ ] Uruchom walidator: `pwsh -File scripts/emulation-checklist.ps1 validate`.
  - [ ] Zaktualizuj wiersz `pc` w `docs/emulation/machines-roadmap.md` (profile, CPU 80486SX/DX/DX2).
  - [ ] Zaktualizuj `docs/architecture.md` (wzmianka o wariantach 80486 w `Cpu.I80386` oraz profilu `pc486-vga`).

- [ ] **9.2. Build i testy tylko projektów objętych zmianą**
  - [ ] Zgodnie z instrukcją użytkownika nie uruchamiaj builda ani testów całego rozwiązania. Buduj tylko zmienione projekty produkcyjne i uruchamiaj ich dedykowane projekty testowe.
  - [ ] Dla rdzenia: `dotnet build src/Emulation/WpfApp4.Emu.Cpu.I80386/WpfApp4.Emu.Cpu.I80386.csproj`; uruchom `tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests` oraz regresyjne `tests/Emulation/WpfApp4.Emu.Cpu.I80386.Tests`.
  - [ ] Dla zmienionych projektów konfiguracji, mapowania, maszyny PC, modułu PC i aplikacji uruchom build konkretnego projektu produkcyjnego oraz odpowiadający mu dedykowany projekt testowy.
  - [ ] Każdy wykonany build ma zakończyć się **0 ostrzeżeń i 0 błędów**; zapisz wynik i zakres uruchomionych testów.

- [ ] **9.3. Weryfikacja w uruchomionej aplikacji przez MCP (`wpfapp4-runtime`)**
  - [ ] Uruchom `WpfApp4` (lub użyj działającej instancji) i sprawdź przez `machine_configure` (`list` / `get`) oraz `emulator_control`:
    - Wybór profilu `pc486-vga` i włączenie maszyny (`power_on`).
    - Odczyt rejestrów przez `emulator_control` (`debug_*`) — potwierdzenie obecności `TR3`–`TR5`, wartości `CR0` i nazwy procesora.
    - Sprawdzenie konfiguratora (`Modules.Configurator`): widoczność płyty `Generic PC 486`, wyboru CPU (`80486dx`/`80486sx`/`80486dx2`) i taktowania `25/33/50/66 MHz`, brak ostrzeżeń walidatora.
    - Zrzut ekranu (`screen_screenshot`) lub zapis logów (`logs_read` z `minLevel: Warning`) potwierdzający brak błędów w trakcie pracy.

---

## Jawnie poza zakresem tego planu (do rozważenia później)
- Emulacja fizycznej pamięci podręcznej L1 (8 KB write-through) i jej spójności DMA — `CD`/`NW`/`INVD`/`WBINVD`/`TR3–5` działają architektonicznie (rejestry, uprawnienia, brak błędów), ale dostępy idą bezpośrednio do szybkiego RAM-u magistrali.
- Magistrala VLB (VESA Local Bus) / PCI — płyta `generic-pc-486` korzysta z obecnej magistrali ISA 16-bit (`AtBus`).
- Rozszerzenia Pentium (`RDTSC`, `CMPXCHG8B`, `CR4`, `PSE`, `VME`, `MSR`).
