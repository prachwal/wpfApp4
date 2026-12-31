using System.Runtime.CompilerServices;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.M6809;

/// <summary>Instruction-level MC6809 core. Bus accesses are visible; individual bus phases are not.</summary>
public sealed partial class Cpu6809 : IDebuggableCpu, IInterruptible, ICpuInstructionSlice, ICpuBatchRunner
{
    private const byte E = 0x80, F = 0x40, H = 0x20, I = 0x10, N = 0x08, Z = 0x04, V = 0x02, C = 0x01;
    private readonly IBus _bus;
    private readonly RegisterValue[] _registers = [
        new("A", 0, 8), new("B", 0, 8), new("D", 0, 16), new("X", 0, 16),
        new("Y", 0, 16), new("U", 0, 16), new("S", 0, 16), new("PC", 0, 16),
        new("DP", 0, 8), new("CC", 0, 8)];
    private ushort _pc, _x, _y, _u, _s;
    private byte _a, _b, _dp, _cc;
    private long _totalCycles;
    private bool _irq, _firq, _nmiPending, _nmiArmed, _sync, _cwai;

    public Cpu6809(IBus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        Reset();
    }

    public string Name => "Motorola 6809";
    public long TotalCycles => _totalCycles;
    public bool Halted => false;
    public uint ProgramCounter => _pc;
    public IReadOnlyList<RegisterValue> Registers { get { UpdateRegisters(); return _registers; } }
    public bool IsInstructionSliceContinuation => false;

    public void Reset()
    {
        _a = _b = _dp = 0;
        _x = _y = _u = _s = 0;
        _cc = I | F;
        _pc = Read16(0xFFFE);
        _totalCycles = 0;
        _irq = _firq = _nmiPending = _sync = _cwai = false;
        _nmiArmed = false;
        UpdateRegisters();
    }

    public CpuStepResult Step() => StepSlice();

    // perf-reviewed 2026-12-31: removed per-instruction UpdateRegisters() (Registers getter updates lazily) + added ICpuBatchRunner.StepBatch.
    public CpuStepResult StepSlice()
    {
        var cycles = ServiceInterrupt();
        if (cycles == 0)
        {
            if (_cwai)
                cycles = 1;
            else if (_sync && !_irq && !_firq && !_nmiPending)
                cycles = 1;
            else
            {
                _sync = false;
                cycles = Execute(Fetch8());
            }
        }
        _totalCycles += cycles;
        return new CpuStepResult(cycles, false);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        var cycles = 0;
        long batchTotal = 0;
        while (cycles < maxCycles)
        {
            var stepCycles = ServiceInterrupt();
            if (stepCycles == 0)
            {
                if (_cwai)
                    stepCycles = 1;
                else if (_sync && !_irq && !_firq && !_nmiPending)
                    stepCycles = 1;
                else
                {
                    _sync = false;
                    stepCycles = Execute(Fetch8());
                }
            }
            if (stepCycles <= 0) break;
            batchTotal += stepCycles;
            cycles += stepCycles;
        }
        _totalCycles += batchTotal;
        halted = false;
        return cycles;
    }

    public long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "A" => _a, "B" => _b, "D" => D, "X" => _x, "Y" => _y,
        "U" => _u, "S" => _s, "PC" => _pc, "DP" => _dp, "CC" => _cc,
        _ => throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name))
    };

    public void SetRegister(string name, long value)
    {
        switch (name.ToUpperInvariant())
        {
            case "A": _a = (byte)value; break;
            case "B": _b = (byte)value; break;
            case "D": D = (ushort)value; break;
            case "X": _x = (ushort)value; break;
            case "Y": _y = (ushort)value; break;
            case "U": _u = (ushort)value; break;
            case "S": _s = (ushort)value; _nmiArmed = true; break;
            case "PC": _pc = (ushort)value; break;
            case "DP": _dp = (byte)value; break;
            case "CC": _cc = (byte)value; break;
            default: throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name));
        }
        UpdateRegisters();
    }

    public void SetIrq(bool asserted) => _irq = asserted;
    public void SetFirq(bool asserted) => _firq = asserted;
    public void RaiseNmi() { if (_nmiArmed) _nmiPending = true; }

    public CpuSnapshot Capture() => new(Name, 1, JsonSerializer.SerializeToUtf8Bytes(new Snapshot(
        _a, _b, _dp, _cc, _x, _y, _u, _s, _pc, _totalCycles, _irq, _firq,
        _nmiPending, _nmiArmed, _sync, _cwai)));

    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != 1)
            throw new ArgumentException("Migawka nie pasuje do rdzenia MC6809.", nameof(snapshot));
        var s = JsonSerializer.Deserialize<Snapshot>(snapshot.State)
            ?? throw new ArgumentException("Nieprawidłowa migawka MC6809.", nameof(snapshot));
        (_a, _b, _dp, _cc, _x, _y, _u, _s, _pc, _totalCycles, _irq, _firq,
            _nmiPending, _nmiArmed, _sync, _cwai) = s;
        UpdateRegisters();
    }

    private ushort D { get => (ushort)(_a << 8 | _b); set { _a = (byte)(value >> 8); _b = (byte)value; } }
    private byte Fetch8() => _bus.Read(_pc++);
    private ushort Fetch16() { var hi = Fetch8(); return (ushort)(hi << 8 | Fetch8()); }
    private byte Read8(ushort address) => _bus.Read(address);
    private ushort Read16(ushort address) => (ushort)(Read8(address) << 8 | Read8((ushort)(address + 1)));
    private void Write16(ushort address, ushort value) { _bus.Write(address, (byte)(value >> 8)); _bus.Write((ushort)(address + 1), (byte)value); }
    private void Push(ref ushort sp, byte value) { _bus.Write(--sp, value); }
    private void Push16(ref ushort sp, ushort value) { Push(ref sp, (byte)value); Push(ref sp, (byte)(value >> 8)); }
    private byte Pull(ref ushort sp) => _bus.Read(sp++);
    private ushort Pull16(ref ushort sp) { var hi = Pull(ref sp); return (ushort)(hi << 8 | Pull(ref sp)); }
    private void UpdateRegisters()
    {
        _registers[0] = _registers[0] with { Value = _a };
        _registers[1] = _registers[1] with { Value = _b };
        _registers[2] = _registers[2] with { Value = D };
        _registers[3] = _registers[3] with { Value = _x };
        _registers[4] = _registers[4] with { Value = _y };
        _registers[5] = _registers[5] with { Value = _u };
        _registers[6] = _registers[6] with { Value = _s };
        _registers[7] = _registers[7] with { Value = _pc };
        _registers[8] = _registers[8] with { Value = _dp };
        _registers[9] = _registers[9] with { Value = _cc };
    }

    private sealed record Snapshot(byte A, byte B, byte DP, byte CC, ushort X, ushort Y,
        ushort U, ushort S, ushort PC, long Cycles, bool Irq, bool Firq, bool NmiPending,
        bool NmiArmed, bool Sync, bool Cwai);
}
