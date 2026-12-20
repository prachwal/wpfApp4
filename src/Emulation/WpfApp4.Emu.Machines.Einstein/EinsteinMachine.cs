using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Einstein;

public sealed record EinsteinSnapshot(
    CpuSnapshot Cpu,
    EinsteinBusSnapshot Bus,
    Tms9918aStateSnapshot Vdp,
    Ay38910StateSnapshot Psg);

public sealed class EinsteinMachine : IMachineFrameDisplay, IAudioStreamSource, IJoystickInput
{
    public const string ProfileEinstein = "einstein";
    public const string ProfileEinstein256 = "einstein-256";

    private readonly Machine _machine;
    private readonly EinsteinBus _bus;
    private readonly CpuZ80 _cpu;
    private readonly IReadOnlyDictionary<string, IDevice> _devices;

    private EinsteinMachine(Machine machine, EinsteinBus bus, CpuZ80 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        _machine = machine;
        _bus = bus;
        _cpu = cpu;
        _devices = devices;
    }

    public Machine Machine => _machine;
    public EinsteinBus Bus => _bus;
    public CpuZ80 Cpu => _cpu;
    public IReadOnlyDictionary<string, IDevice> Devices => _devices;

    public (int Width, int Height) FrameSize => _bus.FrameSize;
    public long FrameVersion => _bus.FrameVersion;
    public int Columns => _bus.Columns;
    public int Rows => _bus.Rows;
    public ReadOnlySpan<byte> TextCells => _bus.TextCells;
    public int SampleRate => _bus.SampleRate;
    public int JoystickPorts => _bus.JoystickPorts;

    public static EinsteinMachine Create(byte[]? biosRom = null, byte[]? diskData = null, string profile = ProfileEinstein)
    {
        bool extended256k = string.Equals(profile, ProfileEinstein256, StringComparison.OrdinalIgnoreCase);
        EinsteinBus bus = new(biosRom, extended256k);
        if (diskData is not null)
        {
            bus.InsertDisk(diskData);
        }

        CpuZ80 cpu = new(bus, bus);
        EinsteinCpuCore core = new(cpu);
        bus.AttachCpu(core);
        bus.SetInterruptVector = cpu.RaiseInterrupt;
        cpu.InterruptAcknowledged += bus.AcknowledgeSerialInterrupt;
        Machine machine = new(core, bus, [bus], new MachineTiming(EinsteinBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new EinsteinMachine(machine, bus, cpu, devices);
    }

    public void Reset() => _machine.Reset();

    public void StepFrame() => _ = _machine.Run(EinsteinBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => _bus.CopyFrameTo(argb);

    public int ReadSamples(Span<short> destination) => _bus.ReadSamples(destination);

    public bool HasTape => _bus.HasTape;
    public bool IsTapePlaying => _bus.IsTapePlaying;
    public bool LoadTape(ReadOnlySpan<byte> wave) => _bus.LoadTape(wave);
    public bool TapeControl(string action) => _bus.TapeControl(action);

    public static string DisassembleAt(ushort address, int count) => string.Empty;

    public EinsteinSnapshot Capture() =>
        new(_machine.Cpu.Capture(), _bus.CaptureState(), _bus.Vdp.CaptureState(), _bus.Psg.CaptureState());

    public void Restore(EinsteinSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _bus.Vdp.RestoreState(snapshot.Vdp);
        _bus.Psg.RestoreState(snapshot.Psg);
        _bus.RestoreState(snapshot.Bus);
        _machine.Cpu.Restore(snapshot.Cpu);
    }

    public void SetJoystick(int port, JoystickButtons buttons) => _bus.SetJoystick(port, buttons);
    public JoystickButtons GetJoystick(int port) => _bus.GetJoystick(port);
    public void SetKey(string keyName, bool pressed) => _bus.SetKey(keyName, pressed);

    private sealed class EinsteinCpuCore(CpuZ80 cpu) : IDebuggableCpu, IInterruptible
    {
        public string Name => cpu.Name;
        public long TotalCycles => cpu.TotalCycles;
        public bool Halted => cpu.Halted;
        public uint ProgramCounter => cpu.ProgramCounter;
        public IReadOnlyList<RegisterValue> Registers => cpu.Registers;

        public void Reset() => cpu.Reset();

        public CpuStepResult Step()
        {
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
