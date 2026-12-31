using System.Runtime.CompilerServices;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502.CycleExact;
using CycleState = WpfApp4.Emu.Cpu.Mos6502.CycleExact.CpuState;
using CycleStatusFlags = WpfApp4.Emu.Cpu.Mos6502.CycleExact.StatusFlags;

namespace WpfApp4.Emu.Cpu.Mos6502;

public sealed class Cpu6502 : IDebuggableCpu, IInterruptible, ICycleSteppedCpu, ICpuBatchRunner
{
    private readonly StateMachineCpuCore _engine;
    private readonly BusAdapter _bus;
    private readonly Cpu6502Variant _variant;
    private bool _soPinHigh = true;
    private bool _hasReset; // the constructor's reset is the power up; later ones are the button
    private readonly RegisterValue[] _registers = [
        new("A", 0, 8), new("X", 0, 8), new("Y", 0, 8),
        new("SP", 0, 8), new("PC", 0, 16), new("P", 0, 8)];

    public Cpu6502(IBus bus, Cpu6502Variant variant = Cpu6502Variant.Nmos6502)
    {
        ArgumentNullException.ThrowIfNull(bus);
        if (!Enum.IsDefined(variant))
            throw new ArgumentOutOfRangeException(nameof(variant));

        _variant = variant;
        _bus = new BusAdapter(bus);
        _engine = new StateMachineCpuCore(_bus, variant switch
        {
            Cpu6502Variant.Nmos6502 => CpuVariants.Nmos6502,
            Cpu6502Variant.Cmos65C02 => CpuVariants.Cmos65C02,
            Cpu6502Variant.Ricoh2A03 => CpuVariants.Nes2A03,
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        });
        Reset();
    }

    public string Name => _variant switch
    {
        Cpu6502Variant.Nmos6502 => "MOS 6502 (NMOS)",
        Cpu6502Variant.Cmos65C02 => "WDC 65C02",
        Cpu6502Variant.Ricoh2A03 => "Ricoh 2A03",
        _ => throw new InvalidOperationException()
    };

    public long TotalCycles => _engine.Cycles;
    public bool Halted => _engine.Jammed || _engine.Stopped;
    public uint ProgramCounter => _engine.State.PC;
    public IReadOnlyList<RegisterValue> Registers { get { UpdateRegisters(); return _registers; } }
    public bool InstructionBoundary => _engine.Pending == 0;
    public bool Rdy { get; set; } = true;

    /// <summary>Reports that an external DMA controller held the CPU's current read cycle through RDY.</summary>
    public void NotifyRdyStall() => _engine.NotifyRdyStall();

    /// <summary>Advances one CPU cycle while RDY holds the current read, sampling interrupt lines without changing CPU state.</summary>
    public void ClockRdyStall() => _engine.Stall();

    public void Reset()
    {
        _soPinHigh = true;
        var preserveDecimalFlag = _variant == Cpu6502Variant.Nmos6502
            && (_engine.State.P & CycleStatusFlags.Decimal) != 0;
        var previousSp = (byte)_engine.State.SP;
        // The Ricoh 2A03 button reset keeps A, X, Y and the flags (nesdev "CPU power up state": only I is set); the NMOS and CMOS variants clear them.
        var keepRegisters = _variant == Cpu6502Variant.Ricoh2A03 && _hasReset;
        var previousState = _engine.State;
        _engine.Reset();
        var low = _bus.Read(0xFFFC);
        var high = _bus.Read(0xFFFD);
        ref var state = ref _engine.State;
        state.PC = (ushort)(low | (high << 8));
        // The reset sequence is an interrupt entry whose three stack writes are reads, so SP drops by 3 (nesdev "CPU power up
        // state"); power up leaves $FD. Only the Ricoh 2A03 does it: the NMOS and CMOS variants keep their $FD (C64 results unchanged).
        state.SP = _variant == Cpu6502Variant.Ricoh2A03 && _hasReset ? (byte)(previousSp - 3) : (byte)0xFD;
        _hasReset = true;
        state.P = CycleStatusFlags.Unused | CycleStatusFlags.InterruptDisable;
        if (keepRegisters)
        {
            state.A = previousState.A;
            state.X = previousState.X;
            state.Y = previousState.Y;
            state.P |= previousState.P;
        }

        if (preserveDecimalFlag)
            state.P |= CycleStatusFlags.Decimal;
        UpdateRegisters();
    }

    // perf-reviewed 2026-12-02: AggressiveInlining; usunięto per-cykl UpdateRegisters (commit f3be42b, perf(6502)).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public BusCycle Tick()
    {
        _bus.BeginCycleCapture();
        ExecuteClockCycle();
        return _bus.LastCycle!.Value;
    }

    public CpuStepResult Step()
    {
        if (Halted)
            return new CpuStepResult(0, true);

        var cycles = 0;
        _bus.EndCycleCapture();
        if (Rdy)
        {
            cycles = _engine.StepInstruction();
        }
        else
        {
            do
            {
                ExecuteClockCycle();
                cycles++;
            }
            while (!InstructionBoundary && !Halted);
        }

        return new CpuStepResult(cycles, Halted);
    }

    // perf-reviewed 2026-12-31: ICpuBatchRunner.StepBatch skips per-step Machine.cs dispatch and EndCycleCapture() when RDY is asserted.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        if (Halted) { halted = true; return 0; }
        var cycles = 0;
        _bus.EndCycleCapture();
        while (cycles < maxCycles && !Halted)
        {
            int stepCycles;
            if (Rdy)
            {
                stepCycles = _engine.StepInstruction();
            }
            else
            {
                stepCycles = 0;
                do
                {
                    ExecuteClockCycle();
                    stepCycles++;
                }
                while (!InstructionBoundary && !Halted);
            }
            if (stepCycles <= 0) break;
            cycles += stepCycles;
        }
        halted = Halted;
        return cycles;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ExecuteClockCycle()
    {
        if (!Rdy && !_engine.NextCycleIsWrite)
        {
            _bus.Read(_engine.NextCycleAddress);
            _engine.Stall();
            return;
        }

        _engine.Tick();
        if (_bus.IsCapturing && _bus.LastCycle is null)
            _bus.Read(_engine.State.PC);
    }

    public CpuSnapshot Capture() => new(Name, 2, JsonSerializer.SerializeToUtf8Bytes(
        new SnapshotState(_engine.CaptureState(), Rdy)));

    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != 2)
            throw new ArgumentException("Migawka nie pasuje do rdzenia MOS 6502.", nameof(snapshot));

        var state = JsonSerializer.Deserialize<SnapshotState>(snapshot.State)
            ?? throw new ArgumentException("Nieprawidłowa migawka rdzenia MOS 6502.", nameof(snapshot));
        _engine.RestoreState(state.EngineState);
        Rdy = state.Rdy;
        UpdateRegisters();
    }

    public long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "A" => _engine.State.A,
        "X" => _engine.State.X,
        "Y" => _engine.State.Y,
        "SP" => _engine.State.SP & 0xFF,
        "PC" => _engine.State.PC,
        "P" => (byte)_engine.State.P,
        _ => throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name))
    };

    public void SetRegister(string name, long value)
    {
        ref var state = ref _engine.State;
        switch (name.ToUpperInvariant())
        {
            case "A": state.A = (byte)value; break;
            case "X": state.X = (byte)value; break;
            case "Y": state.Y = (byte)value; break;
            case "SP": state.SP = (byte)value; break;
            case "PC": state.PC = (ushort)value; break;
            case "P": state.P = (CycleStatusFlags)(byte)value; break;
            default: throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name));
        }
        UpdateRegisters();
    }

    public void SetIrq(bool asserted) => _engine.IrqLevel = asserted;

    /// <summary>Sets the NMOS 6502 SO input; a falling edge latches the overflow flag.</summary>
    public void SetSoPin(bool high)
    {
        if (_soPinHigh && !high)
        {
            ref var state = ref _engine.State;
            state.P |= CycleStatusFlags.Overflow;
        }
        _soPinHigh = high;
    }

    /// <summary>NMI line, true = asserted. The core latches the edge when it goes from false to true.</summary>
    public bool NmiLine { get => _engine.NmiLevel; set => _engine.NmiLevel = value; }

    public void RaiseNmi() => _engine.RaiseNmi();

    /// <summary>
    /// A falling edge of an NMI line that stays low until the program acknowledges its source. Unlike the pulse of
    /// <see cref="RaiseNmi"/> it cannot be lost during an IRQ or BRK entry.
    /// </summary>
    public void RaiseHeldNmi() => _engine.LatchHeldNmiEdge();

    private void UpdateRegisters()
    {
        ref var state = ref _engine.State;
        _registers[0] = _registers[0] with { Value = state.A };
        _registers[1] = _registers[1] with { Value = state.X };
        _registers[2] = _registers[2] with { Value = state.Y };
        _registers[3] = _registers[3] with { Value = state.SP & 0xFF };
        _registers[4] = _registers[4] with { Value = state.PC };
        _registers[5] = _registers[5] with { Value = (byte)state.P };
    }

    private sealed record SnapshotState(StateMachineCpuCore.Snapshot EngineState, bool Rdy);

    private sealed class BusAdapter(IBus bus) : IMemoryBus
    {
        public BusCycle? LastCycle { get; private set; }
        private bool _captureCycle;
        public bool IsCapturing => _captureCycle;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void BeginCycleCapture()
        {
            LastCycle = null;
            _captureCycle = true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void EndCycleCapture()
        {
            _captureCycle = false;
            LastCycle = null;
        }

        // perf-reviewed 2026-12-02: AggressiveInlining na ścieżce odczytu magistrali (commit f3be42b, perf(6502)).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte Read(ushort address)
        {
            var value = bus.Read(address);
            if (_captureCycle)
                LastCycle = new BusCycle(address, value, false);
            return value;
        }

        // perf-reviewed 2026-12-02: AggressiveInlining na ścieżce zapisu magistrali (commit f3be42b, perf(6502)).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(ushort address, byte value)
        {
            bus.Write(address, value);
            if (_captureCycle)
                LastCycle = new BusCycle(address, value, true);
        }
    }
}
