using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.BbcMicro;

public sealed record BbcMicroSnapshot(
    CpuSnapshot Cpu,
    BbcMicroBusSnapshot Bus);

public sealed class BbcMicroMachine : IMachineFrameDisplay, IAudioStreamSource, IJoystickInput
{
    public const string ProfileBbcB = "bbc-b";
    public const string ProfileBbcA = "bbc-a";
    public const string ProfileBbcB8271 = "bbc-b-8271";
    public const string ProfileBbcBTube = "bbc-b-tube";

    private readonly Machine _machine;
    private readonly BbcMicroBus _bus;
    private readonly Cpu6502 _cpu;
    private readonly IReadOnlyDictionary<string, IDevice> _devices;

    private BbcMicroMachine(Machine machine, BbcMicroBus bus, Cpu6502 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        _machine = machine;
        _bus = bus;
        _cpu = cpu;
        _devices = devices;
    }

    public Machine Machine => _machine;
    public BbcMicroBus Bus => _bus;
    public Cpu6502 Cpu => _cpu;
    public IReadOnlyDictionary<string, IDevice> Devices => _devices;

    public (int Width, int Height) FrameSize => _bus.FrameSize;
    public long FrameVersion => _bus.FrameVersion;
    public int Columns => _bus.Columns;
    public int Rows => _bus.Rows;
    public ReadOnlySpan<byte> TextCells => _bus.TextCells;
    public int SampleRate => _bus.SampleRate;
    public int JoystickPorts => _bus.JoystickPorts;

    public static BbcMicroMachine Create(
        byte[]? osRom = null,
        byte[]? basicRom = null,
        byte[]? sidewaysRom = null,
        string profile = ProfileBbcB,
        byte[]? tubeRom = null)
    {
        bool isModelB = !string.Equals(profile, ProfileBbcA, StringComparison.OrdinalIgnoreCase);
        bool useTube = string.Equals(profile, ProfileBbcBTube, StringComparison.OrdinalIgnoreCase);
        if (useTube && tubeRom is null) throw new ArgumentException("Tube profile requires a 6502 Tube ROM.", nameof(tubeRom));
        BbcMicroBus bus = new(osRom, basicRom, isModelB,
            string.Equals(profile, ProfileBbcB8271, StringComparison.OrdinalIgnoreCase), useTube ? tubeRom : null);
        if (sidewaysRom is not null)
        {
            bus.LoadSidewaysRom(14, sidewaysRom);
        }

        Cpu6502 cpu = new(bus);
        BbcMicroCpuCore core = new(cpu, bus);
        bus.AttachCpu(core);
        Machine machine = new(core, bus, [bus], new MachineTiming(BbcMicroBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new BbcMicroMachine(machine, bus, cpu, devices);
    }

    public void Reset() => _machine.Reset();

    public void StepFrame() => _ = _machine.Run(BbcMicroBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => _bus.CopyFrameTo(argb);

    public int ReadSamples(Span<short> destination) => _bus.ReadSamples(destination);

    public BbcMicroSnapshot Capture() => new(_machine.Cpu.Capture(), _bus.CaptureState());

    public void Restore(BbcMicroSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _bus.RestoreState(snapshot.Bus);
        _machine.Cpu.Restore(snapshot.Cpu);
    }

    public void SetJoystick(int port, JoystickButtons buttons) => _bus.SetJoystick(port, buttons);
    public JoystickButtons GetJoystick(int port) => _bus.GetJoystick(port);
    public void SetKey(string keyName, bool pressed) => _bus.SetKey(keyName, pressed);
    public bool TypeText(string text) => _bus.TypeText(text);
    public string ReadScreenText() => _bus.ReadScreenText();
    public void InsertDisk(int drive, IDiskImage image) => _bus.InsertDisk(drive, image);
    public void EjectDisk(int drive) => _bus.EjectDisk(drive);

    // perf-reviewed 2026-12-20: Release 2M cycles, best of five after warmup.
    // RAM loop 73.81 -> 78.11 ms, VIA loop 77.03 -> 69.07 ms, 0 B per run.
    private sealed class BbcMicroCpuCore(Cpu6502 cpu, BbcMicroBus bus) : IDebuggableCpu, IInterruptible
    {
        public string Name => cpu.Name;
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public CpuSnapshot Capture() => cpu.Capture();
        public void Restore(CpuSnapshot snapshot) => cpu.Restore(snapshot);
        public CpuStepResult Step()
        {
            bus.BeginHostInstruction(cpu);
            CpuStepResult step = cpu.Step();
            int waits = bus.EndHostInstruction();
            for (int i = 0; i < waits; i++) cpu.ClockRdyStall();
            return new(step.Cycles + waits, step.Halted);
        }
        public void Reset() => cpu.Reset();
        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
