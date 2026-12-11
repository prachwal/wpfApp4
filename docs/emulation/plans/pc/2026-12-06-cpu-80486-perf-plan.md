# Plan optymalizacji wydajności `Generic PC 386 / 486` (cel: 486DX2 66 MHz)

> **Cel dokumentu:** Zaprojektowanie i wdrożenie bezpiecznych optymalizacji gorących ścieżek (`AtBus`, `Pc386Machine`, `PcEmulatorSession`, `Cpu80386`), które podniosą realną prędkość emulacji `80486DX2` (66 MHz, ~1 cykl/instrukcję) z obecnych ~30% w stronę 100% czasu rzeczywistego — bez zmiany semantyki sprzętu, bez pogorszenia dokładności przerwań/I/O i przy **0 B alokacji** w gorących pętlach.
>
> **Zasada pomiaru (`AGENTS.md` — Emulation Performance):** Każdy etap wymaga pomiaru **przed i po** tą samą metodą (konfiguracja `Release`, najlepszy z 5 przebiegów, 3 uruchomienia) oraz aktualizacji komentarzy `// perf-reviewed YYYY-MM-DD: ...`.

---

## 0. Diagnoza wąskich gardeł (stan przed optymalizacją)

1. **`AtBus` nie implementuje `IWideBus`** (`src/Emulation/WpfApp4.Emu.Machines.Pc/AtBus.cs`):
   - `Cpu80386` owija `AtBus` w `FallbackWideBus`, przez co każdy odczyt/zapis 16- lub 32-bitowy (pobieranie `imm16`/`imm32`/`disp`, stos, `MOV`/`ADD` 32-bit, `REP MOVSD`, tablice deskryptorów i stron) robi **2 lub 4 osobne wywołania** `AtBus.Read`/`Write`, za każdym razem sprawdzając `A20Enabled` i zakresy adresowe.
2. **Koszt i częstotliwość `AtBus.Advance(long cycles)`** (`AtBus.cs:548-589`, `Pc386Machine.cs:64`):
   - Przy `deviceBatchCycles: 64` i zegarze `66 MHz` metoda `AtBus.Advance` wywołuje się **~1,03 mln razy/s**.
   - Każde wywołanie wykonuje kilka 64-bitowych dzieleń/modulo (`/`, `%`), w tym dla `CgaCrtc` i `MdaCrtc` nawet wtedy, gdy na maszynie jest karta VGA (`Ega != null`), oraz tyka urządzenia oparte na `pcCycles` nawet gdy `pcCycles == 0`.
3. **Sztuczne cięcie klatki w `PcEmulatorSession.StepFrame()`** (`src/Modules/WpfApp4.Modules.Pc/Services/PcEmulatorSession.cs:64,631-643`):
   - `SliceCycles = 1024` powoduje, że przy 66 MHz (budżet `1 100 000` cykli/klatkę) nawet **bez żadnych breakpointów** pętla wywołuje `machine.Run(1024)` **1075 razy na klatkę** (~64 500 razy/s), za każdym razem wchodząc w `try/finally { FlushDeviceCycles() }` i sprawdzając `_breakpoints.Contains(...)`.
4. **Narzut na pojedynczy krok w `Machine.RunFastCore` + `Cpu80386.StepSlice`** (`Machine.cs:139-197`, `Cpu80386.Execution.cs:27-40`):
   - `StepSlice` ma `[MethodImpl(MethodImplOptions.NoInlining)]` i blok `try/catch (Cpu80386FaultException)` na **każdą pojedynczą instrukcję** (~20–66 mln razy/s).
   - `CheckAlignment` w `Cpu80386.Operands.cs:176-191` przy każdym dostępie do pamięci odczytuje `CR0`, `RawEflags` i `CurrentPrivilegeLevel` mimo że Alignment Check jest wyłączony przez >99,9% czasu.

---

## Etap 1 — Benchmark bazowy (Release)

- [ ] **1.1. Dodaj benchmark pełnej maszyny 486DX2 66 MHz (`Pc386MachineTests` lub `AtBusPerformanceTests`)**
  - [ ] Dodaj test wydajnościowy w `tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/Pc386MachineTests.cs` (analogiczny do `Run_ShouldNotAllocate_AndReportSpeed`):
    - Pętla real-mode/32-bit z dostępami 32-bit do RAM (np. `MOV EAX,[0400]; ADD EAX,EBX; MOV [0400],EAX; DEC ECX; JNZ loop`) na `80486dx2` @ `66 MHz` z `AtBus` i `VgaAdapter: true` (budżet np. `20_000_000` cykli, best of 5).
    - Raportuj: `ms`, `M cykli/s`, `% czasu rzeczywistego @ 66 MHz`, `alokacje B` (`Assert.Equal(0, allocated)`).
- [ ] **1.2. Zapisz pomiar bazowy (Release, 3 uruchomienia)**
  - [ ] Uruchom w `Release`:
    - `Cpu80386PerformanceTests`
    - `Cpu80486PerformanceTests`
    - `AtBusPerformanceTests`
    - nowy benchmark `Pc386MachineTests` (386 @ 20 MHz i 486DX2 @ 66 MHz)
  - [ ] Zanotuj wyniki „przed” (czas ms, M cykli/s, % czasu rzeczywistego, 0 B).

---

## Etap 2 — `IWideBus` w `AtBus` (eliminacja `FallbackWideBus`)

- [ ] **2.1. Implementacja `IWideBus` w `src/Emulation/WpfApp4.Emu.Machines.Pc/AtBus.cs`**
  - [ ] Dopisz `IWideBus` do listy interfejsów `public sealed class AtBus : IWideBus, ...`.
  - [ ] Zaimplementuj `ReadWord(uint address)`, `ReadDword(uint address)`, `WriteWord(uint address, uint value)` (`ushort`), `WriteDword(uint address, uint value)`:
    - **Gorąca ścieżka RAM (bez narzutu):** gdy cały operand mieści się w gęstym RAM-ie poza oknem wideo/ROM `0xA0000..0xFFFFF` i nie przekracza granicy 1 MiB przy wyłączonym A20:
      - Dla 16-bit: `address + 1 < (uint)_ram.Length` oraz `address` i `address + 1` w tej samej strefie RAM (`address < 0x9FFFFu || address >= 0x100000u` przy `a20Enabled`, albo `address < 0x9FFFFu` przy `!a20Enabled`) → `BinaryPrimitives.ReadUInt16LittleEndian(_ram.AsSpan((int)address, 2))` / `WriteUInt16LittleEndian(...)` (lub bezpieczny odczyt `Unsafe.ReadUnaligned` / `BinaryPrimitives`).
      - Dla 32-bit: analogicznie dla `address + 3 < (uint)_ram.Length` oraz `address <= 0x9FFFCu || (a20Enabled && address >= 0x100000u)` → `BinaryPrimitives.ReadUInt32LittleEndian(...)` / `WriteUInt32LittleEndian(...)`.
    - **Gorąca ścieżka BIOS ROM (odczyt kodu/danych):** gdy `address >= 0xF0000u && address + 3 < 0x100000u` (lub `address >= biosBase`) → bezpośredni odczyt 16/32-bit z `_bios`.
    - **Ścieżka wolna (granice stron, A20 wrap, VGA/EGA, pamięć rozszerzona > DenseRamBytes):** deleguj do pojedynczych wywołań `Read(address + i)` / `Write(address + i, ...)`, zachowując 100% dotychczasowej semantyki (w tym `BeforeDeviceAccess` dla VGA!).
- [ ] **2.2. Testy poprawności i wydajności `AtBus : IWideBus`**
  - [ ] Dodaj testy w `tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/AtBusTests` (lub `Pc386MachineTests`):
    - Odczyt/zapis 16/32-bit w RAM, na granicy `0x9FFFE`/`0x9FFFD` (granica wideo), na granicy `0xFFFFE` przy A20=0 i A20=1, w obszarze BIOS ROM (zapis ignorowany), w obszarze VGA (`BeforeDeviceAccess` wywołane) oraz w pamięci rozszerzonej (`> DenseRamBytes`).
  - [ ] Zmierz w `Release` (przed vs po) i zanotuj zysk.

---

## Etap 3 — Optymalizacja `AtBus.Advance` i skalowanie `deviceBatchCycles`

- [ ] **3.1. Odchudzenie `AtBus.Advance(long cycles)` (`src/Emulation/WpfApp4.Emu.Machines.Pc/AtBus.cs`)**
  - [ ] **Zapisz stałą `_refreshPeriod = _cpuClockHz * 15_085L`** jako `private readonly long` w konstruktorze zamiast mnożyć w każdym wywołaniu `AdvanceRefreshToggle`.
  - [ ] W `AdvanceRefreshToggle(long cpuCycles)`: zastąp kosztowne 64-bitowe `/` i `%` szybką ścieżką bez dzielenia (w 99% wywołań `toggles == 0` lub `1`: `if (_refreshCycles < _refreshPeriod) return;` + pętla `while` lub dzielenie tylko w rzadkim przypadku bardzo dużych partii).
  - [ ] **Pomiń dzielenia CGA/MDA CRTC, gdy aktywna jest karta EGA/VGA (`Ega is not null`)**:
    - Sprawdź testami, czy żaden test VGA/EGA nie czyta `CgaCrtc`/`MdaCrtc` (gdy `Ega != null`, porty `3D4/3D5/3DA` obsługuje `Ega`, nie `CgaCrtc`!). Jeśli nie, wykonuj obliczenia `cgaClocks`/`mdaClocks` tylko gdy `Ega is null` (a `MdaCrtc` tylko gdy `_mdaAdapterPresent || _herculesAdapterPresent`).
  - [ ] **Strażnik `if (pcCycles > 0)`:** wywołania urządzeń taktowanych zegarem bazowym `4,77 MHz` (`Pit`, `Ppi`, `Ega`, `AdLib`, `Com1`, `Com2`, `SerialMouse`, `VirtMouse`) wykonuj tylko wtedy, gdy `pcCycles > 0`.
  - [ ] **Szybki odczyt `A20Enabled`:** sprawdź, czy `A20Enabled` w `AtBus.Read`/`Write` można zcache'ować lub utrzymać jako pojedyncze pole `bool` aktualizowane przy zapisie do 8042 / portu `92h`.

- [ ] **3.2. Skalowanie `deviceBatchCycles` z zegarem CPU (`src/Emulation/WpfApp4.Emu.Machines.Pc/Pc386Machine.cs:64`)**
  - [ ] Zamiast stałego `deviceBatchCycles: 64` dla każdego zegara (20–66 MHz), wylicz partię proporcjonalnie do `clockHz`, zachowując identyczne okno czasowe ~3,2 µs jak dla 386 @ 20 MHz:
    - `var batchCycles = (int)Math.Clamp(clockHz / 312_500L, 64L, 256L);`
    - Daje: `64` @ 20 MHz, `80` @ 25 MHz, `105` @ 33 MHz, `160` @ 50 MHz, `211` @ 66 MHz.
  - [ ] **Bezpieczeństwo czasowe:** każdy dostęp do portu I/O (`In`/`Out`), pamięci wideo (`0xA0000..0xBFFFF`) i każde żądanie przerwania PIC (`IPendingInterruptSource`) nadal natychmiast wymusza `FlushDeviceCycles()`, więc dokładność I/O i IRQ pozostaje 100% niezmieniona.
  - [ ] Zmierz w `Release` (przed vs po) i zweryfikuj wszystkie testy PC/AT/386/486.

---

## Etap 4 — Likwidacja zbędnego cięcia klatki w `PcEmulatorSession.StepFrame()`

- [ ] **4.1. Szybka ścieżka bez breakpointów (`src/Modules/WpfApp4.Modules.Pc/Services/PcEmulatorSession.cs:618-655`)**
  - [ ] W `StepFrame()`:
    - Gdy `_breakpoints.Count == 0`: wykonaj całą klatkę jednym wywołaniem `long executed = machine.Run(budget, CancellationToken.None).CyclesExecuted;` (zamiast 1075 wywołań `Run(1024)` + 1075 sprawdzeń `_breakpoints.Contains(...)` na klatkę!).
    - Gdy `_breakpoints.Count > 0`: zachowaj obecną pętlę `RunInstruction()` z kontrolą `BreakpointHit`.
  - [ ] Sprawdź, czy `ServeSerialUnsafe()` / przerwania / dźwięk nie wymagają wywoływania co `1024` cykle w trakcie jednej klatki (obecnie `ServeSerialUnsafe()` i tak jest **poza** pętlą `while`, raz na klatkę w linii 646, a próbki audio zbiera `AtBus.Advance` wewnątrz `Machine.Run`!).
  - [ ] Zweryfikuj testy `WpfApp4.Modules.Pc.Tests` (w tym breakpointy, serial, audio).

---

## Etap 5 — Optymalizacja gorącej ścieżki `Cpu80386` (jeśli po Etapach 2–4 nadal < 100% @ 66 MHz)

- [ ] **5.1. Cache flagi `_alignmentCheckPossible` w `Cpu80386.Operands.cs`**
  - [ ] Zastąp sprawdzanie `_is486 && (State.CR0 & 0x40000u) != 0 && (State.RawEflags & 0x40000u) != 0 && CurrentPrivilegeLevel == 3` przy każdym `CheckedAddress`/`TryCheckedAddress` szybkim warunkiem `if (!_alignmentCheckEnabled)` na jednym polu `bool`, aktualizowanym w `WriteCr0` (lub `if ((State.CR0 & 0x40000u) == 0) return true;` z `[MethodImpl(MethodImplOptions.AggressiveInlining)]`).
- [ ] **5.2. Redukcja narzutu wywołania na krok (`ICpuBatchExecutor` lub pętla w `Cpu80386`)**
  - [ ] Rozważ opcjonalny interfejs `ICpuBatchRunner` w `WpfApp4.Emu.Abstractions` (implementowany przez `Cpu80386`):
    - Pozwala `Machine.RunFastCore` wykonać do `batchBudget` cykli (do następnego `FlushDeviceCycles` lub przerwania/HALT/wyjątku) wewnątrz **jednego** bloku `try/catch` w `Cpu80386`, zamiast wchodzić w `Machine.RunFastCore` → interfejs `_instructionSlice.StepSlice(maxCycles)` → `try/catch` → `NoInlining StepSliceCore` dla każdej 1-cyklowej instrukcji 486!
    - Wymaganie bezwzględne: przerwać partię natychmiast, gdy zmieni się stan `Halted`, `Shutdown`, `IsInstructionSliceContinuation`, wystąpi przerwanie lub `_pendingInterrupts.InterruptPending && CanAcceptMaskableInterrupt`.
  - [ ] Zmierz w `Release`: `Cpu80386PerformanceTests`, `Cpu80486PerformanceTests`, `Pc386MachineTests` (386 i 486DX2).

---

## Etap 6 — Weryfikacja końcowa i raport wyników

- [ ] **6.1. Testy poprawności i regresji**
  - [ ] `WpfApp4.Emu.Cpu.I80486.Tests` (0 błędów)
  - [ ] `WpfApp4.Emu.Cpu.I80386.Tests` (0 błędów)
  - [ ] `WpfApp4.Emu.Machines.Pc.Tests` (w tym `Pc486RealBiosTests`, `Pc386MachineTests`, `AtBusPerformanceTests`)
  - [ ] `WpfApp4.Modules.Pc.Tests` (0 błędów)
  - [ ] Kompilacja `0` ostrzeżeń, `0` błędów.
- [ ] **6.2. Zestawienie pomiarów przed/po (Release) i markery `// perf-reviewed`**
  - [ ] Zaktualizuj markery `// perf-reviewed YYYY-MM-DD: ...` w `AtBus.cs`, `Pc386Machine.cs`, `PcEmulatorSession.cs`, `Cpu80386.Execution.cs` z konkretnymi liczbami przed/po.
  - [ ] Sprawdź realny wskaźnik `%` prędkości profilu `pc486dx2-vga` w uruchomionej aplikacji (kompilacja `Release` i `Debug`) przez MCP (`emulator_control`).
