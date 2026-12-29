using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Cpu.M68020;
using WpfApp4.Emu.Cpu.M68030;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Amiga;

public enum AmigaVideoOutputMode
{
    Rgb = 0,
    Composite = 1,
    Rtg = 2,
}

public sealed record AmigaMachineSnapshot(CpuSnapshot Cpu, AmigaBusSnapshot Bus, AmigaDeniseSnapshot Denise,
    int Line, int LineCycleRemainder, int EClockRemainder, long TotalFrames, bool LongFrame = true, int ChipCycleRemainder = 0);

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
    public AmigaVideoOutputMode VideoOutputMode { get; set; } = AmigaVideoOutputMode.Rgb;

    public static AmigaMachine Create(AmigaProfile profile, byte[] rom, AmigaMemoryConfiguration? memory = null, byte[]? a2091Rom = null)
    {
        ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(rom);
        AmigaDenise denise = new(); AmigaCustomChips custom = new(denise); AmigaCia8520 ciaA = new(); AmigaCia8520 ciaB = new();
        AmigaBus bus = new(rom, profile, custom, ciaA, ciaB, memory, a2091Rom);
        Cpu68000 cpu = profile.CpuModel switch
        {
            M68kCpuModel.Mc68030 or M68kCpuModel.Mc68ec030 => new Cpu68030(bus, profile.CpuModel),
            M68kCpuModel.Mc68ec020 => new Cpu68020(bus),
            _ => new Cpu68000(bus)
        };
        AmigaMachineClock clock = new(bus, cpu, profile.ClockMultiplier);
        custom.Beam = clock;
        uint chipMask = (uint)(bus.ChipRam.Length - 1);
        custom.Paula.ClockMultiplier = profile.ClockMultiplier;
        custom.Paula.Attach(address => bus.ChipRam[(int)(address & chipMask)], (bit, active) => custom.SetInterruptSource(bit, active), bit => (custom.Intreq & (1 << bit)) != 0);
        custom.Paula.SetAnalogFilterEnabled(true); // A500 fixed 4.42 kHz RC filter (360 ohm + 0.1 uF)
        custom.PaulaSerial.AttachInterrupt((bit, active) => custom.SetInterruptSource(bit, active));
        custom.Paula.Serial = custom.PaulaSerial;
        Machine machine = new(cpu, bus, [clock, custom.Paula], new MachineTiming(profile.CpuClockHz), continueWhenHalted: true);
        machine.Reset();
        AmigaMachine amiga = new(machine, bus, clock);
        clock.KeyboardReset = amiga.Reset;
        return amiga;
    }
    public void Reset() { Bus.ResetDevices(); Machine.Reset(); ((Cpu68000)Machine.Cpu).SetInterruptLevel(Bus.InterruptLevel); }
    public AmigaMachineSnapshot Capture() => new(Machine.Cpu.Capture(), Bus.Capture(), Bus.Custom.Denise.Capture(),
        Clock.Line, Clock.LineCycleRemainder, Clock.EClockRemainder, Clock.TotalFrames, Clock.LongFrame, Clock.ChipCycleRemainder);
    public void Restore(AmigaMachineSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s); Bus.Custom.Denise.Restore(s.Denise); Bus.Restore(s.Bus);
        Clock.Restore(s.Line, s.LineCycleRemainder, s.EClockRemainder, s.TotalFrames, s.LongFrame, s.ChipCycleRemainder); Machine.Cpu.Restore(s.Cpu);
        ((Cpu68000)Machine.Cpu).SetInterruptLevel(Bus.InterruptLevel);
    }
    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != AmigaProfile.Width * AmigaProfile.Height) throw new ArgumentException("Frame must be 640x512 pixels.", nameof(argb));
        if (VideoOutputMode == AmigaVideoOutputMode.Rtg)
        {
            if (Bus.Picasso4 is { } p4)
            {
                argb.Fill(0xFF00_0000u);
                p4.RenderFrame(argb, AmigaProfile.Width, AmigaProfile.Height);
                return FrameVersion;
            }
            if (Bus.Picasso2 is { } p2)
            {
                argb.Fill(0xFF00_0000u);
                p2.RenderFrame(argb, AmigaProfile.Width, AmigaProfile.Height);
                return FrameVersion;
            }
        }
        ReadOnlySpan<uint> src = Bus.Custom.Denise.Frame;
        if (VideoOutputMode is AmigaVideoOutputMode.Rgb or AmigaVideoOutputMode.Rtg)
        {
            src.CopyTo(argb);
        }
        else
        {
            ApplyCompositeFilter(src, argb, AmigaProfile.Width, AmigaProfile.Height);
        }
        return FrameVersion;
    }

    private static void ApplyCompositeFilter(ReadOnlySpan<uint> src, Span<uint> dst, int width, int height)
    {
        for (int line = 0; line < height; line++)
        {
            int rowStart = line * width;
            bool oddLine = (line & 1) != 0;

            uint c0 = src[rowStart];
            RgbToYuv(c0, out int currY, out int currU, out int currV);
            int prevU = currU;
            int prevV = currV;

            for (int x = 0; x < width; x++)
            {
                int nextIndex = x + 1 < width ? rowStart + x + 1 : rowStart + x;
                RgbToYuv(src[nextIndex], out int nextY, out int nextU, out int nextV);

                // Horizontal chroma softening [1, 2, 1] / 4 (zero-allocation sliding window).
                int su = (prevU + (currU << 1) + nextU) >> 2;
                int sv = (prevV + (currV << 1) + nextV) >> 2;

                int y = currY;
                if (oddLine)
                {
                    // Subtle PAL dot-crawl modulation on odd lines strictly along vertical chroma edges.
                    int chromaEdge = nextV - prevV;
                    y += ((x & 1) == 0 ? chromaEdge : -chromaEdge) >> 4;
                }

                dst[rowStart + x] = YuvToArgb(y, su, sv);

                prevU = currU;
                prevV = currV;
                currY = nextY;
                currU = nextU;
                currV = nextV;
            }
        }
    }

    private static void RgbToYuv(uint argb, out int y, out int u, out int v)
    {
        int r = (int)((argb >> 16) & 0xFF);
        int g = (int)((argb >> 8) & 0xFF);
        int b = (int)(argb & 0xFF);
        y = (77 * r + 150 * g + 29 * b) >> 8;
        u = (-43 * r - 85 * g + 128 * b) >> 8;
        v = (128 * r - 107 * g - 21 * b) >> 8;
    }

    private static uint YuvToArgb(int y, int u, int v)
    {
        int r = Math.Clamp(y + ((359 * v) >> 8), 0, 255);
        int g = Math.Clamp(y - ((88 * u + 183 * v) >> 8), 0, 255);
        int b = Math.Clamp(y + ((454 * u) >> 8), 0, 255);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
    }
}

/// <summary>PAL line clock: CIA timers use 68000/10 E-clock; raster timing is line-granular.</summary>
public sealed class AmigaMachineClock(AmigaBus bus, Cpu68000 cpu, int clockMultiplier = 1) : IDevice
{
    private readonly int _clockMultiplier = Math.Max(1, clockMultiplier);
    public string Name => "Amiga OCS raster and CIA clocks";
    /// <summary>Ctrl and both Amiga keys: the keyboard pulls reset.</summary>
    internal Action? KeyboardReset { get; set; }
    public int Line { get; private set; }
    public int LineCycleRemainder { get; private set; }
    public int EClockRemainder { get; private set; }
    public int ChipCycleRemainder { get; private set; }
    public long TotalFrames { get; private set; }
    /// <summary>Agnus LOF: the field of the frame. It flips every frame while LACE is set and stays set otherwise.</summary>
    public bool LongFrame { get; private set; } = true;
    internal void SetLongFrame(bool longFrame) => LongFrame = longFrame;
    public void Reset() { Line=LineCycleRemainder=EClockRemainder=ChipCycleRemainder=0; TotalFrames=0; LongFrame=true; bus.CiaA.Reset(); bus.CiaB.Reset(); cpu.SetInterruptLevel(bus.InterruptLevel); }
    // perf-reviewed 2026-12-08: the blitter check is one field read per call while idle; clock benchmark min 6.74 -> 6.75 ms (same method, 100 frames, 0 B).
    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        if (_clockMultiplier > 1)
        {
            long scaled = cycles + ChipCycleRemainder;
            cycles = scaled / _clockMultiplier;
            ChipCycleRemainder = (int)(scaled % _clockMultiplier);
            if (cycles == 0) return;
        }
        long eClocks = cycles + EClockRemainder;
        int ticks = (int)(eClocks / 10); EClockRemainder = (int)(eClocks % 10);
        bus.CiaA.AdvanceEClock(ticks); bus.CiaB.AdvanceEClock(ticks);
        if (ticks > 0) bus.AdvanceParallelPort(ticks);
        long remaining = cycles;
        long lineTicks = LineCycleRemainder;
        while (remaining > 0)
        {
            long untilLine = AmigaProfile.CpuCyclesPerLine - lineTicks;
            long chunk = Math.Min(remaining, untilLine);
            if (bus.Custom.Blitter.Busy && (bus.Custom.Dmacon & 0x0240) == 0x0240)
            {
                long scaled = bus.Custom.ConsumeBlitterCycles((int)lineTicks, chunk, bus.Custom.Blitter.Remaining);
                if (scaled > 0 && bus.Custom.Blitter.Count(scaled, bus.Custom.Dmacon))
                    bus.Custom.SetInterruptSource(6, true); // BLIT
            }
            lineTicks += chunk;
            remaining -= chunk;
            if (lineTicks == AmigaProfile.CpuCyclesPerLine)
            {
                lineTicks = 0;
                bool lace = (bus.Custom.Denise.Bplcon0 & 0x0004) != 0;
                int frameLines = lace && LongFrame ? AmigaProfile.LinesPerLongFrame : AmigaProfile.LinesPerFrame;
                bool endOfFrame = Line + 1 >= frameLines;
                DrawLine(endOfFrame);
                int floppy = bus.Custom.Floppy.ScanlineTick(bus.Custom.Dmacon, bus.Custom.Adkcon);
                if (floppy != 0) RaiseFloppyEvents(floppy);
                bus.CiaB.ClockTod(); // CIA-B counts horizontal sync, CIA-A vertical
                bus.Keyboard.ClockLine(bus.CiaA);
                if (bus.Keyboard.ResetPending) { KeyboardReset?.Invoke(); return; }
                Line++;
                if (endOfFrame)
                {
                    Line = 0; TotalFrames++; bus.CiaA.ClockTod();
                    LongFrame = !lace || !LongFrame; // LACE: the field alternates
                    bus.Custom.SetInterruptSource(5, true); // VERTB: the vertical blank starts with line 0
                }
            }
        }
        LineCycleRemainder = (int)lineTicks;
        cpu.SetInterruptLevel(bus.InterruptLevel);
    }
    private void RaiseFloppyEvents(int events)
    {
        if ((events & AmigaFloppy.IndexFlag) != 0) { bus.CiaB.SetFlag(false); bus.CiaB.SetFlag(true); } // index pulse on CIA-B FLAG
        if ((events & AmigaFloppy.SyncFlag) != 0) bus.Custom.SetInterruptSource(12, true); // DSKSYN
        if ((events & AmigaFloppy.BlockFlag) != 0) bus.Custom.SetInterruptSource(1, true); // DSKBLK
    }
    // perf-reviewed 2026-12-27: Release best-of-5 (100 frames, Copper waiting $FFFF $FFFE): 108.591 -> 76.873 ms, 0 B;
    // 20 frames with 212 mid-line splits/frame: 21.050 ms, 0 B. Fast path skips Begin/EndScanline when Copper is idle.
    private void DrawLine(bool endOfFrame)
    {
        AmigaCustomChips custom = bus.Custom;
        AmigaCopper copper = custom.Copper;
        if (Line == 0) copper.Restart();
        bool copperDma = (custom.Dmacon & 0x0280) == 0x0280; // DMAEN and COPEN
        if (copperDma)
        {
            copper.StartLine();
            copper.Run(bus.ChipRam, Line, 0x38, custom);
        }
        int row = Line - AmigaProfile.FirstVisibleLine;
        bool bplDma = (custom.Dmacon & 0x0300) == 0x0300; // DMAEN and BPLEN
        bool sprDma = (custom.Dmacon & 0x0220) == 0x0220; // DMAEN and SPREN
        if (!copperDma || copper.IsIdleForRestOfLine(Line, custom.Blitter.Busy))
        {
            custom.Denise.RenderScanline(bus.ChipRam, row, bplDma, LongFrame, sprDma);
        }
        else
        {
            custom.Denise.BeginScanline(bus.ChipRam, row, bplDma, LongFrame, sprDma);
            copper.RunVisible(bus.ChipRam, Line, AmigaCopper.LineClocks, custom);
            custom.Denise.EndScanline(bus.ChipRam, (custom.Dmacon & 0x0300) == 0x0300);
        }
        custom.AccountScanlineDma(custom.Denise.LastLineBitplaneDmaSlots, custom.Denise.LastLineSpriteDmaSlots, copperDma ? copper.LastRunDmaSlots : 0, endOfFrame);
    }
    internal void Restore(int line, int lineCycleRemainder, int eClockRemainder, long totalFrames, bool longFrame = true, int chipCycleRemainder = 0)
    {
        if ((uint)line >= AmigaProfile.LinesPerLongFrame || (uint)lineCycleRemainder >= AmigaProfile.CpuCyclesPerLine || (uint)eClockRemainder >= 10 || (uint)chipCycleRemainder >= (uint)_clockMultiplier || totalFrames < 0)
            throw new ArgumentException("Invalid Amiga clock snapshot.");
        Line=line; LineCycleRemainder=lineCycleRemainder; EClockRemainder=eClockRemainder; ChipCycleRemainder=chipCycleRemainder; TotalFrames=totalFrames; LongFrame=longFrame;
    }
}
