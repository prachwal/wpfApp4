using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.SordM5;

public sealed record SordM5Snapshot(
    CpuSnapshot Cpu,
    SordM5BusSnapshot Bus,
    Tms9918aStateSnapshot Vdp,
    Sn76489Snapshot Psg);

public sealed class SordM5Machine : IMachineFrameDisplay, IAudioStreamSource, IJoystickInput, IMatrixKeyboard
{
    public const string ProfileSordM5 = "sordm5";
    public const string ProfileSordM532k = "sordm5-32k";

    private readonly Machine _machine;
    private readonly SordM5Bus _bus;
    private readonly CpuZ80 _cpu;
    private readonly IReadOnlyDictionary<string, IDevice> _devices;

    private SordM5Machine(Machine machine, SordM5Bus bus, CpuZ80 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        _machine = machine;
        _bus = bus;
        _cpu = cpu;
        _devices = devices;
    }

    public Machine Machine => _machine;
    public SordM5Bus Bus => _bus;
    public CpuZ80 Cpu => _cpu;
    public IReadOnlyDictionary<string, IDevice> Devices => _devices;

    public (int Width, int Height) FrameSize => _bus.FrameSize;
    public long FrameVersion => _bus.FrameVersion;
    public int Columns => _bus.Columns;
    public int Rows => _bus.Rows;
    public ReadOnlySpan<byte> TextCells => _bus.TextCells;
    public int SampleRate => _bus.SampleRate;
    public int JoystickPorts => _bus.JoystickPorts;

    public static SordM5Machine Create(byte[]? biosRom = null, byte[]? cartridgeRom = null, string profile = ProfileSordM5)
    {
        bool is32k = string.Equals(profile, ProfileSordM532k, StringComparison.OrdinalIgnoreCase);
        SordM5Bus bus = new(biosRom, is32k);
        if (cartridgeRom is not null)
        {
            bus.InsertCartridge(cartridgeRom);
            _ = bus.TakeResetRequest();
        }

        CpuZ80 cpu = new(bus, bus);
        SordM5CpuCore core = new(cpu, bus);
        bus.AttachCpu(core);
        bus.AttachVectorInterrupt(cpu.RaiseInterrupt);
        cpu.InterruptAcknowledged += core.DeferInterruptAcknowledgement;
        Machine machine = new(core, bus, [bus], new MachineTiming(SordM5Bus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new SordM5Machine(machine, bus, cpu, devices);
    }

    public void Reset() => _machine.Reset();

    public void StepFrame() => _ = _machine.Run(SordM5Bus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => _bus.CopyFrameTo(argb);

    public int ReadSamples(Span<short> destination) => _bus.ReadSamples(destination);

    public static string DisassembleAt(ushort address, int count) => string.Empty;

    public SordM5Snapshot Capture() =>
        new(_machine.Cpu.Capture(), _bus.CaptureState(), _bus.Vdp.CaptureState(), _bus.Psg.Capture());

    public void Restore(SordM5Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _bus.Vdp.RestoreState(snapshot.Vdp);
        _bus.Psg.Restore(snapshot.Psg);
        _bus.RestoreState(snapshot.Bus);
        _machine.Cpu.Restore(snapshot.Cpu);
    }

    public void SetJoystick(int port, JoystickButtons buttons) => _bus.SetJoystick(port, buttons);
    public JoystickButtons GetJoystick(int port) => _bus.GetJoystick(port);
    public void SetKey(string keyName, bool pressed) => _bus.SetKey(keyName, pressed);
    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed) => _bus.SetPcKey(key, modifiers, pressed);
    public void ReleaseAllKeys() => _bus.ReleaseAllKeys();

    private sealed class SordM5CpuCore(CpuZ80 cpu, SordM5Bus bus) : IDebuggableCpu, IInterruptible
    {
        private bool _interruptAccepted;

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

            CpuStepResult result = cpu.Step();
            if (_interruptAccepted)
            {
                _interruptAccepted = false;
                bus.AcknowledgeInterrupt();
            }

            return result;
        }

        // The Z80 samples the vector after accepting the interrupt, during its acknowledge cycle.
        public void DeferInterruptAcknowledgement() => _interruptAccepted = true;

        public CpuSnapshot Capture() => cpu.Capture();
        public void Restore(CpuSnapshot snapshot) => cpu.Restore(snapshot);
        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
