using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.M6809;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.CoCo;

public sealed record CoCoSnapshot(
    CpuSnapshot Cpu,
    CoCoBusSnapshot Bus,
    Mc6847VdgSnapshot Vdg);

public sealed class CoCoMachine : IMachineFrameDisplay, IMatrixKeyboard
{
    public const string CoCoProfile = CoCoBus.CoCoProfile;
    public const string Dragon32Profile = CoCoBus.Dragon32Profile;

    private CoCoMachine(Machine machine, CoCoBus bus, Cpu6809 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        Machine = machine;
        Bus = bus;
        Cpu = cpu;
        Devices = devices;
    }

    public Machine Machine { get; }
    public CoCoBus Bus { get; }
    public Cpu6809 Cpu { get; }
    public IReadOnlyDictionary<string, IDevice> Devices { get; }
    public string Name => Bus.IsDragon32 ? "Dragon 32" : "TRS-80 Color Computer 2";

    public (int Width, int Height) FrameSize => Bus.FrameSize;
    public long FrameVersion => Bus.FrameVersion;
    public int Columns => Bus.Columns;
    public int Rows => Bus.Rows;
    public ReadOnlySpan<byte> TextCells => Bus.TextCells;

    public static CoCoMachine Create(string profile = CoCoProfile, byte[]? cartridgeRom = null, byte[]? systemRom = null)
    {
        CoCoBus bus = new(profile);
        if (systemRom is not null)
        {
            bus.LoadSystemRom(systemRom);
        }

        if (cartridgeRom is not null)
        {
            bus.LoadCartridge(cartridgeRom);
        }

        Cpu6809 cpu = new(bus);
        CoCoCpuCore core = new(cpu, bus);
        bus.AttachCpu(core, cpu.SetFirq);
        Machine machine = new(core, bus, [bus], new MachineTiming(CoCoBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new CoCoMachine(machine, bus, cpu, devices);
    }

    public void Reset() => Machine.Reset();

    public void StepFrame() => _ = Machine.Run(CoCoBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => Bus.CopyFrameTo(argb);
    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed) => Bus.SetPcKey(key, modifiers, pressed);
    public void ReleaseAllKeys() => Bus.ReleaseAllKeys();

    public string DisassembleAt(ushort address, int instructionCount = 1, IReadOnlySet<ushort>? breakpoints = null) =>
        Disassembler6809.Disassemble(address, instructionCount, addr => Bus.Peek(addr), (ushort)Cpu.ProgramCounter, breakpoints);

    public CoCoSnapshot Capture() =>
        new(Machine.Cpu.Capture(), Bus.CaptureState(), Bus.Vdg.CaptureState());

    public void Restore(CoCoSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Bus.RestoreState(snapshot.Bus);
        Bus.Vdg.RestoreState(snapshot.Vdg, snapshot.Bus.Ram, Bus.DisplayBaseAddress, Bus.RamSize - 1);
        Machine.Cpu.Restore(snapshot.Cpu);
    }

    private sealed class CoCoCpuCore(Cpu6809 cpu, CoCoBus bus) : IDebuggableCpu, IInterruptible
    {
        public string Name => cpu.Name;
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset() => cpu.Reset();

        public CpuStepResult Step()
        {
            if (bus.TakeResetRequest())
            {
                bus.Reset();
                Reset();
            }

            // The CoCo disk interface can hold the CPU until DRQ or INTRQ releases HALT.
            if (bus.DiskCpuHalted) return new CpuStepResult(1, false);

            return cpu.Step();
        }

        public CpuSnapshot Capture() => cpu.Capture();
        public void Restore(CpuSnapshot snapshot) => cpu.Restore(snapshot);
        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
