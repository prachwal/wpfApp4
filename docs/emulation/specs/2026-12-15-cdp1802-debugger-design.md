# CDP1802 — projekt debuggera

## Cel i zakres

Projekt interfejsu debuggera dla maszyny opartej o rdzeń CDP1802 (i warianty CDP1804AC/1805AC/1806AC), zgodny z debuggerami istniejących maszyn (ZX Spectrum, CPC, C64, Atari800, PC). Obejmuje prezentację rejestrów, inspekcję pamięci, deasemblację, breakpointy i powiązanie z MCP. Nie obejmuje wyboru ani budowy maszyny docelowej (np. RCA Elf / VIP / Studio II), jej urządzeń ani asemblera.

## Stan

Projekt. Aktualizacja: 2026-12-15. Zaimplementowane w ramach tego projektu: [Cdp1802Monitor](../../../src/Emulation/WpfApp4.Emu.Cpu.Cdp1802/Cdp1802Monitor.cs) z [testami zgodności](../../../tests/Emulation/WpfApp4.Emu.Cpu.Cdp1802.Tests/Cdp1802MonitorTests.cs) oraz przykładowa pętla sesji z breakpointem (test `Example_debugger_session_stops_on_breakpoint_and_follows_the_q_line`). Pozostałe elementy (deasembler, moduł maszyny) nie istnieją.

## Decyzje projektowe

Debugger nie wprowadza żadnego nowego UI ani kontraktu: całość opiera się na wspólnej infrastrukturze, którą rdzeń CDP1802 już częściowo implementuje.

- Rdzeń implementuje `IDebuggableCpu` (23 rejestry: R0–R15, D, P, X, T, DF, IE, Q) i `ICpuInstructionSlice` — [Cpu.Contracts.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.Cdp1802/Cpu.Contracts.cs).
- Prezentację rejestrów definiuje rdzeń w pliku `Cdp1802Monitor` (wzorce: [Z80Monitor](../../../src/Emulation/WpfApp4.Emu.Cpu.Z80/Z80Monitor.cs), `Mos6502Monitor`), a renderuje ją generyczny [CpuMonitorPanel](../../../src/WpfApp4.Abstractions/Controls/CpuMonitorPanel.xaml) z [CpuMonitorViewModel](../../../src/WpfApp4.Abstractions/ViewModels/CpuMonitorViewModel.cs).
- CPU nie ma rejestru flag, dlatego `DF`, `IE` i `Q` są wystawione jako rejestry 1‑bitowe, a lista flag pozostaje pusta (panel obsługuje ten przypadek: `HasFlags = false`).
- Nazwy rejestrów monitora muszą odpowiadać nazwom z `IDebuggableCpu` — pilnuje tego test zgodności, więc zmiana kontraktu rdzenia złamie build, nie runtime.

### 1. Prezentacja rejestrów — Cdp1802Monitor (zaimplementowane)

Definicja `CpuMonitorDefinition`: grupy `R0-R7`, `R8-R15` (16 bitów) i `State` (D 8, P 4, X 4, T 8, DF 1, IE 1, Q 1), `AddressMask: 0xFFFF`. `ProgramCounter` to `R[P]`, więc wartość PC jest czytelna w monitorze jako rejestr wskazywany przez P.

### 2. Deasembler — DisassemblerCdp1802 (do wykonania)

Import rdzenia nie zawierał deasemblera. Nowy plik w projekcie rdzenia, wzorzec `DisassemblerZ80`: `static string Disassemble(Func<ushort, byte> read, ushort start, int instructionCount)`. Zakres: pełny zestaw podstawowy plus mnemoniki rozszerzeń wariantów AC (prefiksy `68`/`6A`/`6C`), do weryfikacji testami jednostkowymi na złotych śladach już istniejących w projekcie testowym.

### 3. Sesja maszyny (przy budowie modułu maszyny)

Sesja modułu implementuje [IMachineDebugSession](../../../src/WpfApp4.Abstractions/Services/IMachineDebugSession.cs) wg wzorca [ZxSpectrumEmulatorSession](../../../src/Modules/WpfApp4.Modules.ZxSpectrum/Services/ZxSpectrumEmulatorSession.cs):

- breakpointy: `HashSet<ushort>` sprawdzany na `ProgramCounter` po każdym kroku pętli uruchomieniowej; `RunTo` = tymczasowy breakpoint;
- `ReadRegisters` — mapowanie `IDebuggableCpu.Registers` na `CpuRegisterSnapshot`;
- `ReadMemory`/`WriteMemory` — po magistrali maszyny; `CanWriteMemory = true`, `CanWriteRegisters = true`;
- `DisassembleAt` — przez `DisassemblerCdp1802`;
- `MonitorDefinition => Cdp1802Monitor.Instance`; `MaximumDebugAddress = 0xFFFF`.

Szkic pętli sesji (kierunek testowany już przez przykład w projekcie testowym):

```csharp
public bool ToggleBreakpoint(uint address) => _breakpoints.Add((ushort)address) || _breakpoints.Remove((ushort)address);

private bool RunUntilBreakpoint(int maxInstructions)
{
    for (var i = 0; i < maxInstructions; i++)
    {
        _ = machine.RunInstruction();
        if (_breakpoints.Contains((ushort)cpu.ProgramCounter))
        {
            return true; // BreakpointHit
        }
    }

    return false;
}
```

### 4. ViewModel i widok

Moduł maszyny wg [wspólnej anatomii modułu](../../README.md) (`MachineModuleBase` + `RasterMachineViewModel`): nadpisanie `DebugSession`, `RefreshDebugger` i `CreateCpuMonitor("RCA CDP1802", ...)`. Widok: zero nowego XAML — panel inline (`ShowDebugger`) oraz pełnoekranowy workbench zamiast ekranu (`ShowWorkbench`), oba z [MachineViewModelBase.Debugging.cs](../../../src/WpfApp4.Abstractions/ViewModels/MachineViewModelBase.Debugging.cs). Testy VM konstruują ViewModel ręcznie, opcjonalne usługi zostają null.

### 5. Cykle, DMA i I/O (etap 2, opcjonalny)

Szczegóły cykli i transferów DMA/INP/OUT rejestruje osobny obserwator rdzenia (patrz [README rdzenia](../chips/processors/cdp1802/README.md)). Etap 1 nie dodaje dla nich nowego UI; decyzja odroczona do czasu powstania maszyny, bo docelowym nośnikiem byłoby rozszerzenie współdzielonego panelu, a nie widok per-maszyna.

## MCP

Bez nowych narzędzi i bez zmian [EmulatorExtensionContracts.cs](../../../src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs): debugger maszyny jest sterowany i obserwowalny przez istniejący kontrakt `IEmulatorDebuggerController` (otwarcie panelu `IsDebuggerOpen`, rejestry, pamięć, deasemblacja, krokowe wykonywanie, breakpointy, `RunTo`), do którego VM podłącza się przez `IMachineDebugSession`. `docs/mcp-coverage.md` nie zmienia się, dopóki nie powstanie moduł maszyny.

## Kryteria ukończenia

- [x] `Cdp1802Monitor` zgodny z `IDebuggableCpu` (test zgodności nazw i szerokości).
- [x] Przykładowa pętla sesji z breakpointem (test: zatrzymanie na PC, kontynuacja po usunięciu).
- [x] `DisassemblerCdp1802` + testy (pełny zestaw bazowy, w tym cele krótkich i długich gałęzi).
- [x] Moduł maszyny z `IMachineDebugSession`: [Konsola CDP1802](../machines/console1802.md) (`console1802`, maszyna szkoleniowa wg wzorca Konsoli 6502).
- [x] Weryfikacja w działającej aplikacji przez MCP z screenshotem: baner `READY` i echo przez `emulator_control`, panel debuggera otwarty z tytułem „Konsola CDP1802 · RCA CDP1802", rejestry R0–R15/D/P/X/T/DF/IE/Q i deasemblacja przez `debug_inspect`, program z asemblera załadowany przez `emulator_media` `program_load` (tabela Fibonacciego odczytana `debug_read_memory` pod `$1000`).

## Powiązane materiały

- [RCA CDP1802 — rdzeń](../chips/processors/cdp1802/README.md)
- [CpuMonitorDefinition — kontrakt prezentacji](../../../src/Emulation/WpfApp4.Emu.Abstractions/Debugging/CpuMonitorDefinition.cs)
- [Z80Monitor — wzorzec definicji monitora](../../../src/Emulation/WpfApp4.Emu.Cpu.Z80/Z80Monitor.cs)
- [ZxSpectrumEmulatorSession — wzorzec sesji debuggera](../../../src/Modules/WpfApp4.Modules.ZxSpectrum/Services/ZxSpectrumEmulatorSession.cs)
- [docs/README.md — architektura i indeksy](../../README.md)
