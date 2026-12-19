using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Oric;

public sealed record OricSnapshot(
    CpuSnapshot Cpu,
    OricBusSnapshot Bus);

public sealed class OricMachine : IMachineFrameDisplay, IAudioStreamSource, IJoystickInput
{
    public const string ProfileAtmos = "oric-atmos";
    public const string ProfileOric1 = "oric-1";

    private readonly Machine _machine;
    private readonly OricBus _bus;
    private readonly Cpu6502 _cpu;
    private readonly IReadOnlyDictionary<string, IDevice> _devices;

    private OricMachine(Machine machine, OricBus bus, Cpu6502 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        _machine = machine;
        _bus = bus;
        _cpu = cpu;
        _devices = devices;
    }

    public Machine Machine => _machine;
    public OricBus Bus => _bus;
    public Cpu6502 Cpu => _cpu;
    public IReadOnlyDictionary<string, IDevice> Devices => _devices;

    public (int Width, int Height) FrameSize => _bus.FrameSize;
    public long FrameVersion => _bus.FrameVersion;
    public int Columns => _bus.Columns;
    public int Rows => _bus.Rows;
    public ReadOnlySpan<byte> TextCells => _bus.TextCells;
    public int SampleRate => _bus.SampleRate;
    public int JoystickPorts => _bus.JoystickPorts;

    public static OricMachine Create(
        byte[]? rom = null,
        byte[]? microdiscEprom = null,
        string profile = ProfileAtmos)
    {
        bool is48k = !string.Equals(profile, ProfileOric1, StringComparison.OrdinalIgnoreCase);
        OricBus bus = new(rom, microdiscEprom, is48k);
        Cpu6502 cpu = new(bus);
        OricCpuCore core = new(cpu);
        bus.AttachCpu(core);
        Machine machine = new(core, bus, [bus], new MachineTiming(OricBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new OricMachine(machine, bus, cpu, devices);
    }

    public void Reset() => _machine.Reset();

    public void StepFrame() => _ = _machine.Run(OricBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => _bus.CopyFrameTo(argb);

    public int ReadSamples(Span<short> destination) => _bus.ReadSamples(destination);

    public OricSnapshot Capture() => new(_machine.Cpu.Capture(), _bus.CaptureState());

    public void Restore(OricSnapshot snapshot)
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
    public bool LoadTape(ReadOnlySpan<byte> tapData) => _bus.LoadTape(tapData);
    public bool TapeControl(string action) => _bus.TapeControl(action);

    private sealed class OricCpuCore(Cpu6502 cpu) : IDebuggableCpu, IInterruptible
    {
        public string Name => cpu.Name;
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public CpuSnapshot Capture() => cpu.Capture();
        public void Restore(CpuSnapshot snapshot) => cpu.Restore(snapshot);
        public CpuStepResult Step() => cpu.Step();
        public void Reset() => cpu.Reset();
        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
