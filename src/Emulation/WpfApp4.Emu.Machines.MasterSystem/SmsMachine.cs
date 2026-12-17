using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.MasterSystem;

public sealed record SmsSnapshot(
    CpuSnapshot Cpu,
    SmsBusSnapshot Bus,
    SmsVdpSnapshot Vdp,
    Sn76489Snapshot Psg);

public sealed class SmsMachine : IMachineFrameDisplay
{
    public const string SmsProfile = SmsBus.SmsProfile;
    public const string GgProfile = SmsBus.GgProfile;

    private SmsMachine(Machine machine, SmsBus bus, CpuZ80 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        Machine = machine;
        Bus = bus;
        Cpu = cpu;
        Devices = devices;
    }

    public Machine Machine { get; }
    public SmsBus Bus { get; }
    public CpuZ80 Cpu { get; }
    public IReadOnlyDictionary<string, IDevice> Devices { get; }
    public string Name => Bus.IsGameGear ? "Sega Game Gear" : "Sega Master System";

    public (int Width, int Height) FrameSize => Bus.FrameSize;
    public long FrameVersion => Bus.FrameVersion;
    public int Columns => Bus.Columns;
    public int Rows => Bus.Rows;
    public ReadOnlySpan<byte> TextCells => Bus.TextCells;

    public static SmsMachine Create(string profile = SmsProfile, byte[]? cartridgeRom = null)
    {
        SmsBus bus = new(profile);
        if (cartridgeRom is not null)
        {
            bus.LoadCartridge(cartridgeRom);
        }

        CpuZ80 cpu = new(bus, bus);
        SmsCpuCore core = new(cpu, bus);
        bus.AttachCpu(core);
        Machine machine = new(core, bus, [bus], new MachineTiming(SmsBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new SmsMachine(machine, bus, cpu, devices);
    }

    public void Reset() => Machine.Reset();

    public void StepFrame() => _ = Machine.Run(SmsBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => Bus.CopyFrameTo(argb);

    public string DisassembleAt(ushort address, int instructionCount = 1) =>
        DisassemblerZ80.Disassemble(addr => Bus.Read(addr), address, instructionCount);

    public SmsSnapshot Capture() =>
        new(Machine.Cpu.Capture(), Bus.CaptureState(), Bus.Vdp.CaptureState(), Bus.Psg.Capture());

    public void Restore(SmsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Bus.Vdp.RestoreState(snapshot.Vdp);
        Bus.Psg.Restore(snapshot.Psg);
        Bus.RestoreState(snapshot.Bus);
        Machine.Cpu.Restore(snapshot.Cpu);
    }

    private sealed class SmsCpuCore(CpuZ80 cpu, SmsBus bus) : IDebuggableCpu, IInterruptible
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
