using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Svi;

public sealed record SviSnapshot(
    CpuSnapshot Cpu,
    SviBusSnapshot Bus,
    Tms9918aStateSnapshot Vdp,
    Ay38910StateSnapshot Psg);

public sealed class SviMachine : IMachineFrameDisplay, IAudioStreamSource, IJoystickInput, IMatrixKeyboard
{
    public const string ProfileSvi328 = "svi328";
    public const string ProfileSvi318 = "svi318";

    private readonly Machine _machine;
    private readonly SviBus _bus;
    private readonly CpuZ80 _cpu;
    private readonly IReadOnlyDictionary<string, IDevice> _devices;

    private SviMachine(Machine machine, SviBus bus, CpuZ80 cpu, IReadOnlyDictionary<string, IDevice> devices)
    {
        _machine = machine;
        _bus = bus;
        _cpu = cpu;
        _devices = devices;
    }

    public Machine Machine => _machine;
    public SviBus Bus => _bus;
    public CpuZ80 Cpu => _cpu;
    public IReadOnlyDictionary<string, IDevice> Devices => _devices;

    public (int Width, int Height) FrameSize => _bus.FrameSize;
    public long FrameVersion => _bus.FrameVersion;
    public int Columns => _bus.Columns;
    public int Rows => _bus.Rows;
    public ReadOnlySpan<byte> TextCells => _bus.TextCells;
    public int SampleRate => _bus.SampleRate;
    public int JoystickPorts => _bus.JoystickPorts;

    public static SviMachine Create(byte[]? biosRom = null, byte[]? cartridgeRom = null, string profile = ProfileSvi328)
    {
        bool is318 = string.Equals(profile, ProfileSvi318, StringComparison.OrdinalIgnoreCase);
        SviBus bus = new(biosRom, is318);
        if (cartridgeRom is not null)
        {
            bus.InsertCartridge(cartridgeRom);
            _ = bus.TakeResetRequest();
        }

        CpuZ80 cpu = new(bus, bus);
        SviCpuCore core = new(cpu, bus);
        bus.AttachCpu(core);
        Machine machine = new(core, bus, [bus], new MachineTiming(SviBus.ClockHz), continueWhenHalted: true);
        machine.Reset();
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus
        };
        return new SviMachine(machine, bus, cpu, devices);
    }

    public void Reset() => _machine.Reset();

    public void StepFrame() => _ = _machine.Run(SviBus.CyclesPerFrame, CancellationToken.None);

    public long CopyFrameTo(Span<uint> argb) => _bus.CopyFrameTo(argb);

    public int ReadAudioStream(Span<float> buffer) => _bus.ReadAudioStream(buffer);
    public int ReadSamples(Span<short> destination) => _bus.ReadSamples(destination);

    public string DisassembleAt(ushort address, int instructionCount = 1) =>
        DisassemblerZ80.Disassemble(addr => _bus.Read(addr), address, instructionCount);

    public SviSnapshot Capture() =>
        new(_machine.Cpu.Capture(), _bus.CaptureState(), _bus.Vdp.CaptureState(), _bus.Psg.CaptureState());

    public void Restore(SviSnapshot snapshot)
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
    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed) => _bus.SetPcKey(key, modifiers, pressed);
    public void ReleaseAllKeys() => _bus.ReleaseAllKeys();

    private sealed class SviCpuCore(CpuZ80 cpu, SviBus bus) : IDebuggableCpu, IInterruptible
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
