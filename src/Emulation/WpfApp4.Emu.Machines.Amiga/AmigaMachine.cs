using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaMachineSnapshot(CpuSnapshot Cpu, AmigaBusSnapshot Bus, AmigaDeniseSnapshot Denise,
    int Line, int LineCycleRemainder, int EClockRemainder, long TotalFrames);

public sealed class AmigaMachine : IMachineFrameDisplay
{
    private AmigaMachine(Machine machine, AmigaBus bus, AmigaMachineClock clock)
    { Machine = machine; Bus = bus; Clock = clock; }
    public Machine Machine { get; }
    public AmigaBus Bus { get; }
    public AmigaMachineClock Clock { get; }
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public long FrameVersion => Clock.TotalFrames;
    public (int Width, int Height) FrameSize => (AmigaProfile.Width, AmigaProfile.Height);

    public static AmigaMachine Create(AmigaProfile profile, byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(rom);
        AmigaDenise denise = new(); AmigaCustomChips custom = new(denise); AmigaCia8520 ciaA = new(); AmigaCia8520 ciaB = new();
        AmigaBus bus = new(rom, profile, custom, ciaA, ciaB); Cpu68000 cpu = new(bus);
        AmigaMachineClock clock = new(bus, cpu);
        Machine machine = new(cpu, bus, [clock], new MachineTiming(profile.CpuClockHz), continueWhenHalted: true);
        machine.Reset();
        return new AmigaMachine(machine, bus, clock);
    }
    public void Reset() { Bus.ResetDevices(); Machine.Reset(); ((Cpu68000)Machine.Cpu).SetInterruptLevel(Bus.InterruptLevel); }
    public AmigaMachineSnapshot Capture() => new(Machine.Cpu.Capture(), Bus.Capture(), Bus.Custom.Denise.Capture(),
        Clock.Line, Clock.LineCycleRemainder, Clock.EClockRemainder, Clock.TotalFrames);
    public void Restore(AmigaMachineSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s); Bus.Restore(s.Bus); Bus.Custom.Denise.Restore(s.Denise);
        Clock.Restore(s.Line, s.LineCycleRemainder, s.EClockRemainder, s.TotalFrames); Machine.Cpu.Restore(s.Cpu);
        ((Cpu68000)Machine.Cpu).SetInterruptLevel(Bus.InterruptLevel);
    }
    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != AmigaProfile.Width * AmigaProfile.Height) throw new ArgumentException("Frame must be 320x256 pixels.", nameof(argb));
        Bus.Custom.Denise.Frame.CopyTo(argb); return FrameVersion;
    }
}

/// <summary>PAL line clock: CIA timers use 68000/10 E-clock; raster timing is line-granular.</summary>
public sealed class AmigaMachineClock(AmigaBus bus, Cpu68000 cpu) : IDevice
{
    public string Name => "Amiga OCS raster and CIA clocks";
    public int Line { get; private set; }
    public int LineCycleRemainder { get; private set; }
    public int EClockRemainder { get; private set; }
    public long TotalFrames { get; private set; }
    public void Reset() { Line=LineCycleRemainder=EClockRemainder=0; TotalFrames=0; bus.CiaA.Reset(); bus.CiaB.Reset(); cpu.SetInterruptLevel(bus.InterruptLevel); }
    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        long eClocks = cycles + EClockRemainder;
        int ticks = (int)(eClocks / 10); EClockRemainder = (int)(eClocks % 10);
        bus.CiaA.AdvanceEClock(ticks); bus.CiaB.AdvanceEClock(ticks);
        long lineTicks = cycles + LineCycleRemainder;
        while (lineTicks >= AmigaProfile.CpuCyclesPerLine)
        {
            lineTicks -= AmigaProfile.CpuCyclesPerLine;
            if (Line < AmigaProfile.Height) bus.Custom.Denise.RenderScanline(bus.ChipRam, Line);
            bus.CiaB.ClockCnt();
            Line++;
            if (Line == AmigaProfile.Height) bus.Custom.SetInterruptSource(5, true); // VERTB
            if (Line == AmigaProfile.LinesPerFrame)
            {
                Line = 0; TotalFrames++; bus.CiaA.ClockTod();
            }
        }
        LineCycleRemainder = (int)lineTicks;
        cpu.SetInterruptLevel(bus.InterruptLevel);
    }
    internal void Restore(int line, int lineCycleRemainder, int eClockRemainder, long totalFrames)
    {
        if ((uint)line >= AmigaProfile.LinesPerFrame || (uint)lineCycleRemainder >= AmigaProfile.CpuCyclesPerLine || (uint)eClockRemainder >= 10 || totalFrames < 0)
            throw new ArgumentException("Invalid Amiga clock snapshot.");
        Line=line; LineCycleRemainder=lineCycleRemainder; EClockRemainder=eClockRemainder; TotalFrames=totalFrames;
    }
}
