using System.Runtime.CompilerServices;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80.CycleEngine;
using IMemoryBus = WpfApp4.Emu.Cpu.Z80.CycleEngine.IMemoryBus;
using IPortBus = WpfApp4.Emu.Abstractions.IPortBus;

namespace WpfApp4.Emu.Cpu.Z80;

// perf-reviewed 2026-12-02: Z80 +61% (commit 80f5d4f, perf: optimize Z80 ...).
public sealed class CpuZ80 : IDebuggableCpu, IInterruptible, IMemoryBus, CycleEngine.IPortBus, ICpuBatchRunner
{
    private static readonly JsonSerializerOptions SnapshotOptions = new() { IncludeFields = true };
    private readonly IBus _bus;
    private readonly IPortBus _ports;
    private readonly Z80Core _core;
    private readonly RegisterValue[] _registers =
    [
        new("A",0,8),new("F",0,8),new("B",0,8),new("C",0,8),new("D",0,8),new("E",0,8),new("H",0,8),new("L",0,8),
        new("A'",0,8),new("F'",0,8),new("B'",0,8),new("C'",0,8),new("D'",0,8),new("E'",0,8),new("H'",0,8),new("L'",0,8),
        new("IX",0,16),new("IY",0,16),new("SP",0,16),new("PC",0,16),new("I",0,8),new("R",0,8),new("IFF1",0,1),new("IFF2",0,1),new("IM",0,2),new("WZ",0,16),
    ];

    public CpuZ80(IBus bus, IPortBus ports)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(ports);
        _bus = bus;
        _ports = ports;
        _core = new Z80Core(this, this) { TrackPins = false };
        UpdateRegisters();
    }

    public string Name => "Zilog Z80";
    public long TotalCycles => _core.Cycles;
    public bool Halted => _core.Halted;
    public uint ProgramCounter => _core.State.PC;
    public ushort MemPtr => _core.State.WZ;
    public bool TrackPins { get => _core.TrackPins; set => _core.TrackPins = value; }
    /// <summary>Insert the standard MSX wait state on each M1 opcode fetch.</summary>
    public bool M1Wait { get => _core.M1Wait; set => _core.M1Wait = value; }
    /// <summary>Synchronizes a peripheral to the T-state of a port access within the current instruction.</summary>
    public Action<int>? PortAccessStarting { get; set; }
    public IZ80OpcodeFetchObserver? OpcodeFetchObserver { get => _core.OpcodeFetchObserver; set => _core.OpcodeFetchObserver = value; }
    public IReadOnlyList<RegisterValue> Registers { get { UpdateRegisters(); return _registers; } }
    public void SetInterruptMode(int mode)
    {
        if (mode is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(mode));
        _core.State.IM=(byte)mode;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RaiseInterrupt(byte dataBus) { _core.InterruptDataBus=dataBus; _core.IrqLevel=true; }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetIrq(bool asserted) => _core.IrqLevel=asserted;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RaiseNmi() => _core.RequestNmi();

    /// <summary>Direct B read for machine interrupt pumps: <see cref="Registers"/> rebuilds the
    /// whole snapshot on every access, which is too costly per instruction (ZX81 row sampling).</summary>
    public byte RegB => _core.State.B;

    /// <summary>Direct R read (low 7 bits count M1 fetches, bit 7 sticks from the last LD R,A) —
    /// the ZX81 ULA watches R on the refresh bus through its interrupt pump.</summary>
    public byte RegR => _core.State.R;

    /// <summary>Direct I read for video glyph lookup; avoids rebuilding the debugger register snapshot.</summary>
    public byte RegI => _core.State.I;

    /// <summary>IFF1 without the <see cref="GetRegister"/> overhead — for interrupt pumps that must
    /// gate a request the way the core's own acceptance does.</summary>
    public bool Iff1 => _core.State.IFF1;

    /// <summary>True in the one-instruction window after EI, in which the core still rejects a
    /// maskable interrupt (Z80Core tests EI != 0 at the next boundary). Pumps gate on this so their
    /// bookkeeping only advances when the interrupt is really about to be serviced.</summary>
    public bool InterruptBlockedByEiShadow => _core.State.EI != 0;

    /// <summary>Zgłaszane, gdy CPU przyjmuje maskowalne przerwanie (potwierdzenie dla układu, np. Gate Array).</summary>
    public event Action? InterruptAcknowledged { add => _core.MaskableInterruptAccepted += value; remove => _core.MaskableInterruptAccepted -= value; }

    public void Reset() { _core.Reset(); UpdateRegisters(); }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CpuStepResult Step()
    {
        if (_core.Jammed) return new CpuStepResult(0, true);
        int cycles = _core.StepInstruction();
        return new CpuStepResult(cycles, _core.Halted);
    }

    // perf-reviewed 2026-12-31: ICpuBatchRunner.StepBatch runs Z80Core.StepInstruction() in a tight loop when batchDevices is enabled.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        var cycles = 0;
        var core = _core;
        while (cycles < maxCycles && !core.Jammed)
        {
            var stepCycles = core.StepInstruction();
            if (stepCycles <= 0) break;
            cycles += stepCycles;
            if (core.Halted) break;
        }
        halted = core.Halted || core.Jammed;
        return cycles;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    byte IMemoryBus.Read(ushort address) => _bus.Read(address);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void IMemoryBus.Write(ushort address, byte value) => _bus.Write(address, value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    byte CycleEngine.IPortBus.Input(ushort port)
    {
        PortAccessStarting?.Invoke(_core.InstructionTState);
        return _ports.In(port);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void CycleEngine.IPortBus.Output(ushort port, byte value)
    {
        PortAccessStarting?.Invoke(_core.InstructionTState);
        _ports.Out(port, value);
    }

    public CpuSnapshot Capture()
    {
        if (_core.Pending!=0) throw new InvalidOperationException("Migawkę Z80 można zapisać tylko na granicy instrukcji.");
        return new CpuSnapshot(Name,1,JsonSerializer.SerializeToUtf8Bytes(new Snapshot(_core.State,_core.Halted,_core.Cycles,_core.IrqLevel,_core.NmiLevel,_core.PendingNmi,_core.ResetLevel,_core.InterruptDataBus),SnapshotOptions));
    }

    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if(snapshot.CpuName!=Name||snapshot.FormatVersion!=1) throw new ArgumentException("Migawka nie pasuje do rdzenia Z80.",nameof(snapshot));
        var state=JsonSerializer.Deserialize<Snapshot>(snapshot.State,SnapshotOptions)??throw new ArgumentException("Nieprawidłowa migawka Z80.",nameof(snapshot));
        _core.Reset(state.State.PC);
        _core.RestoreBoundaryState(state.State,state.Halted,state.Cycles);
        _core.IrqLevel=state.Irq; _core.NmiLevel=state.Nmi; if(state.NmiPending)_core.RequestNmi(); _core.ResetLevel=state.Reset; _core.InterruptDataBus=state.InterruptDataBus;
        UpdateRegisters();
    }

    public long GetRegister(string name)
    {
        var s=_core.State;
        return name.ToUpperInvariant() switch
        {
            "A"=>s.A,"F"=>s.F,"B"=>s.B,"C"=>s.C,"D"=>s.D,"E"=>s.E,"H"=>s.H,"L"=>s.L,
            "A'"=>s.AF_>>8,"F'"=>s.AF_&0xFF,"B'"=>s.BC_>>8,"C'"=>s.BC_&0xFF,"D'"=>s.DE_>>8,"E'"=>s.DE_&0xFF,"H'"=>s.HL_>>8,"L'"=>s.HL_&0xFF,
            "AF"=>(s.A<<8)|s.F,"BC"=>(s.B<<8)|s.C,"DE"=>(s.D<<8)|s.E,"HL"=>(s.H<<8)|s.L,"AF'"=>s.AF_,"BC'"=>s.BC_,"DE'"=>s.DE_,"HL'"=>s.HL_,
            "IX"=>s.IX,"IY"=>s.IY,"SP"=>s.SP,"PC"=>s.PC,"I"=>s.I,"R"=>s.R,"IFF1"=>s.IFF1?1:0,"IFF2"=>s.IFF2?1:0,"IM"=>s.IM,"WZ"=>s.WZ,
            _=>throw new ArgumentException($"Nieznany rejestr: {name}.",nameof(name))
        };
    }

    public void SetRegister(string name,long value)
    {
        ref var s=ref _core.State;
        switch(name.ToUpperInvariant())
        {
            case "A":s.A=(byte)value;break;case "F":s.F=(byte)value;break;case "B":s.B=(byte)value;break;case "C":s.C=(byte)value;break;case "D":s.D=(byte)value;break;case "E":s.E=(byte)value;break;case "H":s.H=(byte)value;break;case "L":s.L=(byte)value;break;
            case "A'":s.AF_=(ushort)((s.AF_&0xFF)|((byte)value<<8));break;case "F'":s.AF_=(ushort)((s.AF_&0xFF00)|(byte)value);break;case "B'":s.BC_=(ushort)((s.BC_&0xFF)|((byte)value<<8));break;case "C'":s.BC_=(ushort)((s.BC_&0xFF00)|(byte)value);break;
            case "D'":s.DE_=(ushort)((s.DE_&0xFF)|((byte)value<<8));break;case "E'":s.DE_=(ushort)((s.DE_&0xFF00)|(byte)value);break;case "H'":s.HL_=(ushort)((s.HL_&0xFF)|((byte)value<<8));break;case "L'":s.HL_=(ushort)((s.HL_&0xFF00)|(byte)value);break;
            case "AF":s.A=(byte)(value>>8);s.F=(byte)value;break;case "BC":s.B=(byte)(value>>8);s.C=(byte)value;break;case "DE":s.D=(byte)(value>>8);s.E=(byte)value;break;case "HL":s.H=(byte)(value>>8);s.L=(byte)value;break;
            case "AF'":s.AF_=(ushort)value;break;case "BC'":s.BC_=(ushort)value;break;case "DE'":s.DE_=(ushort)value;break;case "HL'":s.HL_=(ushort)value;break;
            case "IX":s.IX=(ushort)value;break;case "IY":s.IY=(ushort)value;break;case "SP":s.SP=(ushort)value;break;case "PC":s.PC=(ushort)value;break;case "I":s.I=(byte)value;break;case "R":s.R=(byte)value;break;case "IFF1":s.IFF1=value!=0;break;case "IFF2":s.IFF2=value!=0;break;case "IM":SetInterruptMode((int)value);break;case "WZ":s.WZ=(ushort)value;break;
            default:throw new ArgumentException($"Nieznany rejestr: {name}.",nameof(name));
        }
        UpdateRegisters();
    }

    private void UpdateRegisters()
    {
        var s=_core.State;
        _registers[0]=_registers[0] with{Value=s.A};_registers[1]=_registers[1] with{Value=s.F};
        _registers[2]=_registers[2] with{Value=s.B};_registers[3]=_registers[3] with{Value=s.C};
        _registers[4]=_registers[4] with{Value=s.D};_registers[5]=_registers[5] with{Value=s.E};
        _registers[6]=_registers[6] with{Value=s.H};_registers[7]=_registers[7] with{Value=s.L};
        _registers[8]=_registers[8] with{Value=s.AF_>>8};_registers[9]=_registers[9] with{Value=s.AF_&0xFF};
        _registers[10]=_registers[10] with{Value=s.BC_>>8};_registers[11]=_registers[11] with{Value=s.BC_&0xFF};
        _registers[12]=_registers[12] with{Value=s.DE_>>8};_registers[13]=_registers[13] with{Value=s.DE_&0xFF};
        _registers[14]=_registers[14] with{Value=s.HL_>>8};_registers[15]=_registers[15] with{Value=s.HL_&0xFF};
        _registers[16]=_registers[16] with{Value=s.IX};_registers[17]=_registers[17] with{Value=s.IY};
        _registers[18]=_registers[18] with{Value=s.SP};_registers[19]=_registers[19] with{Value=s.PC};
        _registers[20]=_registers[20] with{Value=s.I};_registers[21]=_registers[21] with{Value=s.R};
        _registers[22]=_registers[22] with{Value=s.IFF1?1:0};_registers[23]=_registers[23] with{Value=s.IFF2?1:0};
        _registers[24]=_registers[24] with{Value=s.IM};_registers[25]=_registers[25] with{Value=s.WZ};
    }
    private sealed record Snapshot(Z80State State,bool Halted,long Cycles,bool Irq,bool Nmi,bool NmiPending,bool Reset,byte InterruptDataBus);
}
