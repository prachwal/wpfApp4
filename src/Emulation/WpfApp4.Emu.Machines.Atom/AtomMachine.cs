using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Atom;

public sealed record AtomSnapshot(
    CpuSnapshot Cpu,
    AtomBusSnapshot Bus);

public sealed class AtomMachine : IMachineFrameDisplay, IAudioStreamAvailability, IMatrixKeyboard
{
    public const string AtomProfile = AtomBus.AtomProfile;
    public const string Atom2kProfile = AtomBus.Atom2kProfile;

    private AtomMachine(Machine machine, AtomBus bus, Cpu6502 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        Machine = machine;
        Bus = bus;
        Cpu = cpu;
        Devices = devices;
    }

    public Machine Machine { get; }
    public AtomBus Bus { get; }
    public Cpu6502 Cpu { get; }
    public IReadOnlyDictionary<string, IDevice> Devices { get; }
    public static string Name => "Acorn Atom";

    public (int Width, int Height) FrameSize => Bus.FrameSize;
    public long FrameVersion => Bus.FrameVersion;
    public int SampleRate => Bus.SampleRate;
    public int Columns => Bus.Columns;
    public int Rows => Bus.Rows;
    public ReadOnlySpan<byte> TextCells => Bus.TextCells;
    public bool HasAudioStream => true;

    public static AtomMachine Create(string profile = AtomProfile, byte[]? utilityRom = null, byte[]? basicRom = null, byte[]? program = null)
    {
        AtomBus bus = new(profile);
        if (utilityRom is not null)
        {
            bus.LoadUtilityRom(utilityRom);
        }
        if (basicRom is not null)
        {
            bus.LoadBasicRom(basicRom);
        }
        if (program is not null)
        {
            bus.LoadProgram(program, 0x1000); // Default program load address in RAM
        }

        Cpu6502 cpu = new(bus);
        AtomCpuCore core = new(cpu, bus);
        Machine machine = new(core, bus, [bus], new MachineTiming(AtomBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new AtomMachine(machine, bus, cpu, devices);
    }

    public void Reset() => Machine.Reset();

    public void StepFrame() => _ = Machine.Run(AtomBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => Bus.CopyFrameTo(argb);

    public int ReadSamples(Span<short> destination) => Bus.ReadSamples(destination);

    public void SetKey(string keyName, bool pressed) => Bus.SetKey(keyName, pressed);
    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed) => Bus.SetPcKey(key, modifiers, pressed);
    public void ReleaseAllKeys() => Bus.ReleaseAllKeys();

    public AtomSnapshot Capture() => new(Machine.Cpu.Capture(), Bus.CaptureState());

    public void Restore(AtomSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Bus.RestoreState(snapshot.Bus);
        Machine.Cpu.Restore(snapshot.Cpu);
    }

    private sealed class AtomCpuCore(Cpu6502 cpu, AtomBus bus) : IDebuggableCpu, IInterruptible
    {
        public string Name => cpu.Name;
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset() => cpu.Reset();

        public CpuStepResult Step()
        {
            bus.Advance(1);
            cpu.SetIrq(bus.ViaIrq);
            cpu.NmiLine = bus.Fdc?.Interrupt == true;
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
