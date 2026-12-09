using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStMachineSnapshot(CpuSnapshot Cpu, byte[] Ram, AtariStBusSnapshot Bus);

public sealed class AtariStMachine : IMachineFrameDisplay
{
    private long _frameVersion;
    private readonly uint[] _frame = new uint[AtariStShifter.Width * AtariStShifter.Height];

    private AtariStMachine(Machine machine, AtariStProfile profile, AtariStBus bus, AtariStShifter shifter, Mfp68901 mfp, AtariStIkbd ikbd, AtariStDmaFdc dma)
    { Machine = machine; Profile = profile; Bus = bus; Shifter = shifter; Mfp = mfp; Ikbd = ikbd; Dma = dma; }

    public Machine Machine { get; }
    public AtariStProfile Profile { get; }
    public AtariStBus Bus { get; }
    public AtariStShifter Shifter { get; }
    public Mfp68901 Mfp { get; }
    public AtariStIkbd Ikbd { get; }
    public AtariStDmaFdc Dma { get; }
    public long FrameVersion => _frameVersion;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int Columns => 0;
    public int Rows => 0;
    public (int Width, int Height) FrameSize => (AtariStShifter.Width, AtariStShifter.Height);

    public static AtariStMachine Create(AtariStProfile profile, byte[] tosRom)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(tosRom);
        var shifter = new AtariStShifter();
        var mfp = new Mfp68901(profile.CpuClockHz);
        mfp.GpipInput = profile.IsMono ? (byte)0x7F : (byte)0xFF; // GPIP7 is active low for the SM124 mono sense.
        var ikbd = new AtariStIkbd(mfp);
        var dma = new AtariStDmaFdc();
        dma.AttachMfp(mfp);
        var ym = new Ay38910(clockHz: 2_000_000);
        var bus = new AtariStBus(profile, tosRom, shifter, mfp, ikbd, dma, ym);
        var cpu = new Cpu68000(bus);
        bus.AttachCpu(cpu);
        var machine = new Machine(cpu, bus, [bus], new MachineTiming(profile.CpuClockHz), continueWhenHalted: true);
        return new AtariStMachine(machine, profile, bus, shifter, mfp, ikbd, dma);
    }

    public void Reset() { Bus.Reset(); Machine.Reset(); }
    public AtariStMachineSnapshot Capture() => new(Machine.Cpu.Capture(), (byte[])Bus.Ram.Clone(), Bus.CaptureState());
    public void Restore(AtariStMachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram.Length != Bus.Ram.Length) throw new ArgumentException("Snapshot profile RAM size does not match this Atari ST.", nameof(snapshot));
        Array.Copy(snapshot.Ram, Bus.Ram, Bus.Ram.Length);
        Bus.RestoreState(snapshot.Bus);
        Machine.Cpu.Restore(snapshot.Cpu);
        ((Cpu68000)Machine.Cpu).SetInterruptLevel(Bus.InterruptLevel);
    }
    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != _frame.Length) throw new ArgumentException("Frame must be 640x400 pixels.", nameof(argb));
        Shifter.Frame.CopyTo(_frame);
        _frame.CopyTo(argb);
        return ++_frameVersion;
    }
}
