using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000MachineSnapshot(CpuSnapshot Cpu, X68000BusSnapshot Bus, int FrameRateRemainder, long Frames);

public sealed class X68000Machine : IMachineFrameDisplay
{
    private int _frameRateRemainder;

    private X68000Machine(Machine machine, X68000Bus bus) { Machine = machine; Bus = bus; }
    public Machine Machine { get; }
    public X68000Bus Bus { get; }
    public long Frames { get; private set; }
    public long FrameVersion => Frames;
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public (int Width, int Height) FrameSize => (X68000Profile.Width, X68000Profile.Height);

    public static X68000Machine Create(X68000Profile profile, byte[] iplRom, byte[] cgRom)
    {
        ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(iplRom); ArgumentNullException.ThrowIfNull(cgRom);
        X68000Bus bus = new(profile, iplRom, cgRom); // Overlay must be set before Cpu68000's constructor reads reset vectors.
        Cpu68000 cpu = new(bus);
        bus.AttachCpu(cpu);
        Machine machine = new(cpu, bus, [bus], new MachineTiming(profile.CpuClockHz), continueWhenHalted: true);
        return new X68000Machine(machine, bus);
    }

    public long AdvanceFrame(CancellationToken cancellationToken = default)
    {
        int cycles = X68000Profile.CpuCyclesPerFrameNumerator / X68000Profile.FramesPerSecond;
        _frameRateRemainder += X68000Profile.CpuCyclesPerFrameNumerator % X68000Profile.FramesPerSecond;
        if (_frameRateRemainder >= X68000Profile.FramesPerSecond) { cycles++; _frameRateRemainder -= X68000Profile.FramesPerSecond; }
        long executed = Machine.Run(cycles, cancellationToken).CyclesExecuted;
        Frames++;
        return executed;
    }

    public void Reset()
    {
        Bus.Reset(); // Set IPL overlay first; Cpu.Reset then reads initial SSP and PC from the ROM mirror.
        Machine.Reset(); _frameRateRemainder = 0; Frames = 0;
    }

    public X68000MachineSnapshot Capture() => new(Machine.Cpu.Capture(), Bus.Capture(), _frameRateRemainder, Frames);
    public void Restore(X68000MachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if ((uint)snapshot.FrameRateRemainder >= X68000Profile.FramesPerSecond || snapshot.Frames < 0) throw new ArgumentException("Invalid X68000 machine snapshot.", nameof(snapshot));
        Bus.Restore(snapshot.Bus); Machine.Cpu.Restore(snapshot.Cpu); _frameRateRemainder = snapshot.FrameRateRemainder; Frames = snapshot.Frames;
    }
    public long CopyFrameTo(Span<uint> argb) { X68000TextVideo.Render(Bus, argb); return Frames; }
}
