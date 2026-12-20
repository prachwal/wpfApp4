using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Mtx;

public sealed record MtxSnapshot(
    CpuSnapshot Cpu,
    MtxBusSnapshot Bus,
    Tms9918aStateSnapshot Vdp,
    Sn76489Snapshot Psg);

public sealed class MtxMachine : IMachineFrameDisplay, IAudioStreamSource, IJoystickInput, IMatrixKeyboard
{
    public const string ProfileMtx500 = "mtx500";
    public const string ProfileMtx512 = "mtx512";

    private readonly Machine _machine;
    private readonly MtxBus _bus;
    private readonly CpuZ80 _cpu;
    private readonly IReadOnlyDictionary<string, IDevice> _devices;

    private MtxMachine(Machine machine, MtxBus bus, CpuZ80 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        _machine = machine;
        _bus = bus;
        _cpu = cpu;
        _devices = devices;
    }

    public Machine Machine => _machine;
    public MtxBus Bus => _bus;
    public CpuZ80 Cpu => _cpu;
    public IReadOnlyDictionary<string, IDevice> Devices => _devices;

    public (int Width, int Height) FrameSize => _bus.FrameSize;
    public long FrameVersion => _bus.FrameVersion;
    public int Columns => _bus.Columns;
    public int Rows => _bus.Rows;
    public ReadOnlySpan<byte> TextCells => _bus.TextCells;
    public int SampleRate => _bus.SampleRate;
    public int JoystickPorts => _bus.JoystickPorts;

    public static MtxMachine Create(byte[]? osRom = null, byte[]? pagedRom = null, byte[]? cartridgeRom = null, string profile = ProfileMtx512)
    {
        bool is512 = !string.Equals(profile, ProfileMtx500, StringComparison.OrdinalIgnoreCase);
        MtxBus bus = new(osRom, pagedRom, is512);
        if (cartridgeRom is not null)
        {
            bus.InsertCartridge(cartridgeRom);
            _ = bus.TakeResetRequest();
        }

        CpuZ80 cpu = new(bus, bus);
        MtxCpuCore core = new(cpu, bus);
        bus.AttachCpu(core);
        bus.SetInterruptVector = cpu.RaiseInterrupt;
        cpu.InterruptAcknowledged += bus.AcknowledgeInterrupt;
        Machine machine = new(core, bus, [bus], new MachineTiming(MtxBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new MtxMachine(machine, bus, cpu, devices);
    }

    public void Reset() => _machine.Reset();

    public void StepFrame() => _ = _machine.Run(MtxBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => _bus.CopyFrameTo(argb);

    public int ReadSamples(Span<short> destination) => _bus.ReadSamples(destination);

    public static string DisassembleAt(ushort address, int count) => string.Empty;

    public MtxSnapshot Capture() =>
        new(_machine.Cpu.Capture(), _bus.CaptureState(), _bus.Vdp.CaptureState(), _bus.Psg.Capture());

    public void Restore(MtxSnapshot snapshot)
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

    private sealed class MtxCpuCore(CpuZ80 cpu, MtxBus bus) : IDebuggableCpu, IInterruptible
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
            if (bus.TakeResetRequest())
            {
                bus.Reset();
                Reset();
            }
            return cpu.Step();
        }

        public void Reset() => cpu.Reset();
        public long GetRegister(string name) => cpu.GetRegister(name);
        public void SetRegister(string name, long value) => cpu.SetRegister(name, value);
        public void SetIrq(bool asserted) => cpu.SetIrq(asserted);
        public void RaiseNmi() => cpu.RaiseNmi();
    }
}
