# Plan optymalizacji wydajności `Cpu80386` / `80486DX2` — Faza 2 (z weryfikacją MCP)

> **Przeznaczenie:** Instrukcja krok po kroku do wykonania przez model realizacyjny (np. Haiku / Flash).  
> **Punkt wyjścia (Release, best of 5, 20M cykli @ 66 MHz):**
> - Tryb rzeczywisty (`Run486Dx2_Ram32Loop_ShouldNotAllocate_AndReportSpeed`): `634.0 ms` (`31.54 M cyc/s`, **47.8%** real-time, `40 B`).
> - V86 + stronicowanie (`Run486Dx2_V86PagedRam32Loop_ShouldNotAllocate_AndReportSpeed`): `762.4 ms` (`26.23 M cyc/s`, **39.7%** real-time, `40 B`).
> - Żywa aplikacja `WpfApp4` (`Release`, `pc486dx2-vga`, FreeDOS + `Jemm386`): `19.7 FPS` (**33%**).
>
> **Cel Fazy 2:** Zbliżyć się do **55–65% real-time** w benchmarku V86/Real (i **~45–50% / 27–30 FPS** w żywej aplikacji), przy **0 B / < 4096 B alokacji**, **0 ostrzeżeń**, **0 błędów** i **0 regresji** w testach.

---

## Zasady obowiązkowe przed rozpoczęciem
1. **Nie wolno** wykonywać `git commit` ani `git push` (chyba że użytkownik poprosi).
2. Po **każdym etapie** uruchamiaj dokładnie te same benchmarki w `Release` (best of 5) i zapisuj zmierzone liczby `przed -> po`. Jeśli etap nie daje zysku (lub pogarsza tryb bez stronicowania), **cofnij go** przed przejściem dalej.
3. Na Windows w sandboxie zawsze używaj przed `dotnet`:
   ```powershell
   $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
   ```
   oraz flag `--no-restore --disable-build-servers -m:1`, a testy uruchamiaj **sekwencyjnie** (nigdy równolegle).
4. Zapisuj komentarze `// perf-reviewed YYYY-MM-DD: <co zmieniono; pomiar przed -> po>` w zmienionych gorących metodach.
5. **Zero regresji poprawności:** wszystkie testy z sekcji Weryfikacja muszą przejść w `Release`.

---

## Etap 0 — Pomiar bazowy (BEFORE)
Uruchom przed pierwszą edycją i zanotuj wyniki:
```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/WpfApp4.Emu.Machines.Pc.Tests.csproj -c Release --no-restore --disable-build-servers -m:1 --filter "FullyQualifiedName~Run486Dx2_" --logger "console;verbosity=detailed"
```

---

## Etap 1 — Bezpośredni dostęp do gęstego RAM-u (`IDirectRamBus`)

**Problem:** Każdy bajt instrukcji oraz każdy odczyt/zapis operandu w RAM przechodzi przez wirtualne wywołanie `IWideBus.Read*` / `Write*` w `AtBus`, gdzie za każdym razem sprawdzane są `A20Enabled`, przedziały VGA/BIOS i wywoływane `BinaryPrimitives`.

### Zmiany w plikach
1. **`src/Emulation/WpfApp4.Emu.Abstractions/EmulationContracts.cs`**
   - Dodaj interfejs:
     ```csharp
     public interface IDirectRamBus : IWideBus
     {
         byte[] DenseRam { get; }
         uint LowRamEnd { get; }      // np. 0xA0000 (koniec konwencjonalnego RAM przed VGA)
         uint HighRamStart { get; }   // np. 0x100000 (początek RAM powyżej BIOS)
         bool A20Enabled { get; }
     }
     ```
2. **`src/Emulation/WpfApp4.Emu.Machines.Pc/AtBus.cs`**
   - Dopisz `IDirectRamBus` do listy interfejsów klasy `AtBus`.
   - Zaimplementuj właściwości (wykorzystaj istniejące `_ram` i `A20Enabled`):
     ```csharp
     byte[] IDirectRamBus.DenseRam => _ram;
     uint IDirectRamBus.LowRamEnd => 0xA0000u;
     uint IDirectRamBus.HighRamStart => 0x100000u;
     ```
   - **Nie zmieniaj** logiki `BeforeDeviceAccess`, VGA (`0xA0000..0xBFFFF`), BIOS ROM (`0xC0000..0xFFFFF`) ani `_extendedRamPages`.
3. **`src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.cs` i `Cpu80386.Operands.cs`**
   - W konstruktorze `Cpu80386` zapisz:
     ```csharp
     private readonly IDirectRamBus? _directRamBus;
     private readonly byte[]? _denseRam;
     private readonly uint _lowRamEnd;
     private readonly uint _highRamStart;
     ```
   - Dodaj małe `[MethodImpl(MethodImplOptions.AggressiveInlining)]` helpery `ReadPhysicalByte`, `ReadPhysicalWord`, `ReadPhysicalDword`, `WritePhysicalByte`, `WritePhysicalWord`, `WritePhysicalDword`:
     - Szybka ścieżka dla niskiego RAM-u: `if (ram is not null && address < lowEnd - (size - 1))` → bezpośredni odczyt/zapis z `ram` (`ram[address]` lub `Unsafe.ReadUnaligned<ushort/uint>(ref ram[address])` / `BinaryPrimitives`).
     - Szybka ścieżka dla wysokiego gęstego RAM-u: `if (ram is not null && address >= _highRamStart && address + (size - 1) < (uint)ram.Length && _directRamBus!.A20Enabled)` → bezpośredni odczyt/zapis w `ram`.
     - W każdym innym przypadku (VGA `0xA0000..0xBFFFF`, BIOS ROM `0xC0000..0xFFFFF`, A20=0 dla `>= 1 MB`, extended RAM `>= ram.Length`, albo magistrala bez `IDirectRamBus`) → fallback do `_physicalBus.Read*` / `_physicalBus.Write*`.
   - Użyj tych helperów w `ReadLinear`, `WriteLinear`, `ReadLinearPaged`, `WriteLinearPaged` (tylko dla fizycznych adresów po tłumaczeniu).
4. **Opcjonalnie w Etapie 1 (jeśli daje dodatkowy zysk):**
   - W `StepSliceCore` (`Cpu80386.Execution.cs`): gdy `fetchBus == _physicalBus` i `unchecked(fetchBase + startEip)` mieści się w niskim RAM-ie (`< _lowRamEnd - 15u`) lub w wysokim gęstym RAM-ie przy `A20Enabled`, odczyt `firstByte` może iść bezpośrednio z `_denseRam[physStart]`.
5. **Krytyczne niezmienniki:**
   - Zapis do BIOS ROM (`0xC0000..0xFFFFF`) musi pozostać ignorowany (dlatego zakres `0xA0000..0xFFFFF` ZAWSZE idzie przez `_physicalBus`).
   - Dostęp do VGA (`0xA0000..0xBFFFF`) musi wywoływać `BeforeDeviceAccess` (zawsze przez `_physicalBus`).
   - Przy `A20Enabled == false` adresy `>= 0x100000` muszą zawijać bit 20 (zawsze przez `_physicalBus`).
   - Test `WideBus_ShouldHandleRamBiosVideoBoundaryAndA20WrapCorrectly` oraz `Pc486RealBiosTests` muszą przejść bez zmian.

### Weryfikacja Etapu 1
- Uruchom benchmark `Run486Dx2_*` w `Release` i zapisz wynik `Etap 0 -> Etap 1`.
- Uruchom `WpfApp4.Emu.Cpu.I80486.Tests` i `Pc386MachineTests`.

---

## Etap 2 — 1-elementowy cache strony danych (paging) + szybka ścieżka `TryCheckedAddress`

**Problem:** W trybie V86 / chronionym ze stronicowaniem (`CR0.PG=1`) każdy odczyt/zapis danych nadal indeksuje 4096-elementową tablicę `_tlb`, a `TryCheckedAddress` / `CheckedAddress` kopiuje struct `Cpu80386SegmentCache` i sprawdza wszystkie warunki na każdy dostęp.

### Zmiany w plikach
1. **`src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.cs` i `Cpu80386.Paging.cs`**
   - Dodaj dwa lekkie 1-elementowe cache'e danych:
     - Odczyt: `_dataReadTlbGen`, `_dataReadTlbPage`, `_dataReadTlbPhys`, `_dataReadTlbUser`.
     - Zapis: `_dataWriteTlbGen`, `_dataWriteTlbPage`, `_dataWriteTlbPhys`, `_dataWriteTlbKey` (np. `(byte)((user ? 1 : 0) | (writeProtect ? 2 : 0))`).
   - W `FlushTlb()` zeruj `_codeTlbGeneration = 0; _dataReadTlbGen = 0; _dataWriteTlbGen = 0;`.
   - W `InvalidateTlbPage(uint linearAddress)` zeruj odpowiedni cache, jeśli `linearPage` pasuje.
   - W `TranslateLinearReadPaged` (dla `supervisor == false`) sprawdź najpierw `_dataReadTlbGen == _tlbGeneration && _dataReadTlbPage == linearPage && _dataReadTlbUser == user`; przy trafieniu zwróć `_dataReadTlbPhys | (linearAddress & 0xFFFu)`. Przy chybieniu zaktualizuj cache po udanym tłumaczeniu.
   - Analogicznie w `TranslateLinearWritePaged` (dla `supervisor == false`) — pamiętaj, żeby cache zapisu zapisywać dopiero po upewnieniu się, że strona jest `Writable` i ma ustawiony bit `Dirty`!
2. **`src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.Operands.cs`**
   - W `TryCheckedAddress` i `CheckedAddress` użyj `ref readonly var cache = ref State.SegmentCaches[(int)segment]` zamiast kopiowania przez wartość (`SegmentCache(segment)`).
   - Dodaj szybką ścieżkę na początku `TryCheckedAddress`:
     - Jeśli `cache.Valid && (cache.AccessRights & 0x1E) == 0x12` (zwykły segment danych, zapisywalny, nie expand-down) oraz `(ulong)offset + (uint)((width >> 3) - 1) <= cache.Limit` oraz `(!_is486 || (State.CR0 & 0x40000u) == 0)`:
       zwróć od razu `linearAddress = unchecked(cache.Base + offset); return true;`.
     - W przeciwnym razie wykonaj istniejącą pełną walidację (`ValidateSegmentAddress` / `CheckAlignment`).

### Weryfikacja Etapu 2
- Uruchom benchmark `Run486Dx2_*` w `Release` i zapisz wynik `Etap 1 -> Etap 2`.
- Uruchom pełne `WpfApp4.Emu.Cpu.I80486.Tests` (w tym `Cpu80486PagingAndAlignmentTests`) oraz `WpfApp4.Emu.Cpu.I80386.Tests` (w tym `Cpu80386PagingTests`, `PagingV86AcceptanceTests`).

---

## Etap 3 — Odchudzenie gorącej pętli `StepBatch` / `StepSliceCore`

**Problem:** Każda instrukcja w `StepBatch` robi wywołanie `StepSliceCore` (`[NoInlining]`), wywołuje `ElapseCoprocessor`, sprawdza `suppressTrap` (RF), `TF`, `PendingNmi`, `PendingMaskableInterrupt`, `Halted`, `_repeatContinuation` i czyści kilka pól nawet w zwykłym kroku bez wyjątków.

### Zmiany w plikach
1. **`src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.Coprocessor.cs`**
   - Sprawdź metodę `ElapseCoprocessor(int cycles)`: upewnij się, że ma `[MethodImpl(MethodImplOptions.AggressiveInlining)]` i szybki warunek `if (_coprocessorBusyCycles == 0) return;` (lub odpowiednik używany w pliku — nie zmieniaj zachowania FPU!).
2. **`src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.Execution.cs`**
   - W `StepSliceCore`:
     - Zamiast osobnych gałęzi dla `PendingNmi`, `PendingMaskableInterrupt`, `Halted`, połącz rzadkie stany w szybki warunek (np. `if (state.Halted || state.PendingNmi || state.PendingMaskableInterrupt)` — jeśli `false`, natychmiast przejdź do fetch!).
     - Zamiast zawsze zerować `LastFaultVector = null; LastFaultMessage = null;`, zeruj je tylko gdy `LastFaultVector is not null` (w 99.99% kroków omija 2 zapisy i barierę GC dla referencji `string?`!).
     - Sprawdź w benchmarku, czy usunięcie `[MethodImpl(MethodImplOptions.NoInlining)]` z `StepSliceCore` przyspiesza czy spowalnia `StepBatch` (zmierz oba warianty w `Release` i zostaw szybszy!).
3. **Dodaj komentarze `// perf-reviewed YYYY-MM-DD: ...`** w zmodyfikowanych metodach/klasach z dokładnymi liczbami z pomiarów.

### Weryfikacja Etapu 3
- Uruchom benchmark `Run486Dx2_*` oraz `Cpu80386PerformanceTests` / `Cpu80486PerformanceTests` w `Release` i zapisz wynik `Etap 2 -> Etap 3`.

---

## Etap 4 — Pełna weryfikacja testami, uruchomienie aplikacji `Release` i pomiar przez MCP

### 4.1 Pełny zestaw testów (0 ostrzeżeń, 0 błędów)
Uruchom sekwencyjnie w `Release`:
```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$tests = @(
    @{ Proj = 'tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests/WpfApp4.Emu.Cpu.I80486.Tests.csproj'; Filter = '' },
    @{ Proj = 'tests/Emulation/WpfApp4.Emu.Cpu.I80386.Tests/WpfApp4.Emu.Cpu.I80386.Tests.csproj'; Filter = '' },
    @{ Proj = 'tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/WpfApp4.Emu.Machines.Pc.Tests.csproj'; Filter = 'FullyQualifiedName~Pc386MachineTests|FullyQualifiedName~Pc486RealBiosTests|FullyQualifiedName~AtBusPerformanceTests' },
    @{ Proj = 'tests/Modules/WpfApp4.Modules.Pc.Tests/WpfApp4.Modules.Pc.Tests.csproj'; Filter = '' }
)
foreach ($t in $tests) {
    if ($t.Filter) {
        dotnet test $t.Proj -c Release --no-restore --disable-build-servers -m:1 --nologo -v minimal --filter $t.Filter
    } else {
        dotnet test $t.Proj -c Release --no-restore --disable-build-servers -m:1 --nologo -v minimal
    }
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
```
Dodatkowo sprawdź spójność checklisty:
```powershell
pwsh -NoProfile -File scripts/emulation-checklist.ps1 validate
```

### 4.2 Zbudowanie i uruchomienie `WpfApp4` w `Release`
1. Zbuduj aplikację w `Release` (upewnij się, że 0 ostrzeżeń i 0 błędów):
   ```powershell
   $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
   dotnet build src/WpfApp4/WpfApp4.csproj -c Release --no-restore --disable-build-servers -m:1 --nologo -v minimal
   ```
   *(Jeśli build zgłosi zablokowany plik `WpfApp4.exe`, poinformuj użytkownika, że trzeba zamknąć działającą instancję — nie zabijaj jej bez zgody.)*
2. Uruchom aplikację w tle (poza sandboxem, żeby była dostępna na `http://127.0.0.1:51923` i widoczna dla użytkownika, z `IsDaemon: true`):
   ```powershell
   dotnet run --project src/WpfApp4/WpfApp4.csproj -c Release --no-build
   ```
3. Poczekaj, aż `GET http://127.0.0.1:51923/health` zwróci HTTP 200.

### 4.3 Pomiar wydajności w żywej aplikacji przez MCP (`POST http://127.0.0.1:51923/mcp`)
Wykonaj krótki skrypt Python/PowerShell (`BypassSandbox: true`, tylko do odpytania `127.0.0.1:51923`), który przez JSON-RPC 2.0 na `/mcp`:
1. Wywoła `app_get_state` — sprawdzi listę maszyn na stronie startowej.
2. Otworzy istniejącą maszynę `pc486dx2-vga` (lub doda nową przez `machines_control` `add` + `open` i ustawi profil `pc486dx2-vga` przez `emulator_control` `set_profile`).
3. Jeśli maszyna ma zamontowany obraz (np. FreeDOS + `Jemm386` z `images/boot-floppies/freedos-486-diag.img` lub dysk twardy), uruchomi ją (`emulator_control` `run`), odczeka ~10–15 s na boot i ustabilizowanie licznika.
4. Pobierze **3 próbki co 2 s** przez `emulator_control` (`action: "status"`) oraz odczyta z drzewa UI (`ui_inspect_tree`) pasek statusu (MHz, FPS, %, liczba cykli) i sprawdzi `logs_read` (`minLevel: "Warning"`) pod kątem ewentualnych błędów.
5. Wykona zrzut ekranu emulatora (`renderer_capture` lub `screen_screenshot`) w celu potwierdzenia poprawnego obrazu.

### 4.4 Raport końcowy
Przygotuj krótkie podsumowanie z:
1. Tabelą wyników `Release` dla każdego etapu (`Etap 0` → `Etap 1` → `Etap 2` → `Etap 3`) — osobno dla `Ram32Loop` (real mode) i `V86PagedRam32Loop` (`CR0.PG=1`).
2. Wynikiem pomiaru z żywej aplikacji przez MCP (FPS, % real-time, cykle, status logów).
3. Listą zmodyfikowanych plików i wynikiem wszystkich uruchomionych testów.
