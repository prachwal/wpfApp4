using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.CreatiVision;

public sealed record CreatiVisionSnapshot(
    CpuSnapshot Cpu,
    CreatiVisionBusSnapshot Bus,
    Tms9918aStateSnapshot Vdp,
    Sn76489Snapshot Psg);

public sealed class CreatiVisionMachine : IMachineFrameDisplay, IAudioStreamSource, IJoystickInput
{
    public const string ProfileCreatiVision = "creativision";

    private readonly Machine _machine;
    private readonly CreatiVisionBus _bus;
    private readonly Cpu6502 _cpu;
    private readonly IReadOnlyDictionary<string, IDevice> _devices;

    private CreatiVisionMachine(Machine machine, CreatiVisionBus bus, Cpu6502 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        _machine = machine;
        _bus = bus;
        _cpu = cpu;
        _devices = devices;
    }

    public Machine Machine => _machine;
    public CreatiVisionBus Bus => _bus;
    public Cpu6502 Cpu => _cpu;
    public IReadOnlyDictionary<string, IDevice> Devices => _devices;

    public (int Width, int Height) FrameSize => _bus.FrameSize;
    public long FrameVersion => _bus.FrameVersion;
    public int Columns => _bus.Columns;
    public int Rows => _bus.Rows;
    public ReadOnlySpan<byte> TextCells => _bus.TextCells;
    public int SampleRate => _bus.SampleRate;
    public int JoystickPorts => _bus.JoystickPorts;

    public static CreatiVisionMachine Create(byte[]? biosRom = null, byte[]? cartridgeRom = null)
    {
        CreatiVisionBus bus = new(biosRom);
        if (cartridgeRom is not null)
        {
            bus.InsertCartridge(cartridgeRom);
            _ = bus.TakeResetRequest();
        }

        Cpu6502 cpu = new(bus);
        CreatiVisionCpuCore core = new(cpu, bus);
        bus.AttachCpu(core);
        Machine machine = new(core, bus, [bus], new MachineTiming(CreatiVisionBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new CreatiVisionMachine(machine, bus, cpu, devices);
    }

    public void Reset() => _machine.Reset();

    public void StepFrame() => _ = _machine.Run(CreatiVisionBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => _bus.CopyFrameTo(argb);

    public int ReadSamples(Span<short> destination) => _bus.ReadSamples(destination);

    public CreatiVisionSnapshot Capture() =>
        new(_machine.Cpu.Capture(), _bus.CaptureState(), _bus.Vdp.CaptureState(), _bus.Psg.Capture());

    public void Restore(CreatiVisionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _bus.Vdp.RestoreState(snapshot.Vdp);
        _bus.Psg.Restore(snapshot.Psg);
        _bus.RestoreState(snapshot.Bus);
        _machine.Cpu.Restore(snapshot.Cpu);
    }

    public void SetJoystick(int port, JoystickButtons buttons) => _bus.SetJoystick(port, buttons);
    public JoystickButtons GetJoystick(int port) => _bus.GetJoystick(port);

    private sealed class CreatiVisionCpuCore(Cpu6502 cpu, CreatiVisionBus bus) : IDebuggableCpu, IInterruptible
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
