using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.ColecoVision;

public sealed record ColecoVisionSnapshot(
    CpuSnapshot Cpu,
    ColecoVisionBusSnapshot Bus,
    Tms9918aStateSnapshot Vdp,
    Sn76489Snapshot Psg);

public sealed class ColecoVisionMachine : IMachineFrameDisplay
{
    public const string ProfileName = "colecovision";

    private ColecoVisionMachine(Machine machine, ColecoVisionBus bus, CpuZ80 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        Machine = machine;
        Bus = bus;
        Cpu = cpu;
        Devices = devices;
    }

    public Machine Machine { get; }
    public ColecoVisionBus Bus { get; }
    public CpuZ80 Cpu { get; }
    public IReadOnlyDictionary<string, IDevice> Devices { get; }

    public (int Width, int Height) FrameSize => Bus.FrameSize;
    public long FrameVersion => Bus.FrameVersion;
    public int Columns => Bus.Columns;
    public int Rows => Bus.Rows;
    public ReadOnlySpan<byte> TextCells => Bus.TextCells;

    public static ColecoVisionMachine Create(byte[]? biosRom = null, byte[]? cartridgeRom = null)
    {
        ColecoVisionBus bus = new(biosRom);
        if (cartridgeRom is not null)
        {
            bus.InsertCartridge(cartridgeRom);
            _ = bus.TakeResetRequest();
        }

        CpuZ80 cpu = new(bus, bus);
        ColecoVisionCpuCore core = new(cpu, bus);
        bus.AttachCpu(core);
        Machine machine = new(core, bus, [bus], new MachineTiming(ColecoVisionBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new ColecoVisionMachine(machine, bus, cpu, devices);
    }

    public void Reset() => Machine.Reset();

    public void StepFrame() => _ = Machine.Run(ColecoVisionBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => Bus.CopyFrameTo(argb);

    public string DisassembleAt(ushort address, int instructionCount = 1) =>
        DisassemblerZ80.Disassemble(addr => Bus.Read(addr), address, instructionCount);

    public ColecoVisionSnapshot Capture() =>
        new(Machine.Cpu.Capture(), Bus.CaptureState(), Bus.Vdp.CaptureState(), Bus.Psg.Capture());

    public void Restore(ColecoVisionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Bus.Vdp.RestoreState(snapshot.Vdp);
        Bus.Psg.Restore(snapshot.Psg);
        Bus.RestoreState(snapshot.Bus);
        Machine.Cpu.Restore(snapshot.Cpu);
    }

    private sealed class ColecoVisionCpuCore(CpuZ80 cpu, ColecoVisionBus bus) : IDebuggableCpu, IInterruptible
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
