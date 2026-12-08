using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.SinclairQl;

/// <summary>Sinclair QL hardware model; 68008 bus timing/contention is not represented by Cpu68000.</summary>
public sealed class SinclairQlMachine : IMachineFrameDisplay
{
    private readonly uint[] _frame = new uint[Zx8301Video.Width * Zx8301Video.Height];
    private long _frameVersion;

    private SinclairQlMachine(Machine machine, SinclairQlBus bus, Zx8301Video video, Zx8302Peripheral peripheral, QlIpcHle ipc)
    {
        Machine = machine; Bus = bus; Video = video; Peripheral = peripheral; Ipc = ipc;
    }

    public Machine Machine { get; }
    public SinclairQlBus Bus { get; }
    public Zx8301Video Video { get; }
    public Zx8302Peripheral Peripheral { get; }
    public QlIpcHle Ipc { get; }
    public long FrameVersion => _frameVersion;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int Columns => 0;
    public int Rows => 0;
    public (int Width, int Height) FrameSize => (Zx8301Video.Width, Zx8301Video.Height);

    public static SinclairQlMachine Create(SinclairQlProfile profile, byte[] rom, uint rtcSeconds = 0)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Zx8301Video video = new();
        Cpu68000? cpu = null;
        Zx8302Peripheral peripheral = new(video, level => cpu?.SetInterruptLevel(level), rtcSeconds);
        SinclairQlBus bus = new(rom, profile.RamBytes, peripheral);
        cpu = new Cpu68000(bus);
        Machine machine = new(cpu, bus, [peripheral], new MachineTiming(SinclairQlProfile.CpuClockHz));
        return new SinclairQlMachine(machine, bus, video, peripheral, peripheral.Ipc);
    }

    public SinclairQlMachineSnapshot Capture() => new(Machine.Cpu.Capture(), Bus.Memory.ToArray(), Peripheral.Capture());

    public void Restore(SinclairQlMachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Memory is not { Length: 0x100000 }) throw new ArgumentException("Invalid Sinclair QL memory snapshot.", nameof(snapshot));
        Machine.Cpu.Restore(snapshot.Cpu);
        snapshot.Memory.CopyTo(Bus.Memory, 0);
        Peripheral.Restore(snapshot.Peripheral);
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != _frame.Length) throw new ArgumentException("Buffer must be 512x256 pixels.", nameof(argb));
        Video.Render(Bus.Memory, Peripheral.VideoMode, _frame);
        _frame.CopyTo(argb);
        return ++_frameVersion;
    }

    public void Reset() => Machine.Reset();
}
