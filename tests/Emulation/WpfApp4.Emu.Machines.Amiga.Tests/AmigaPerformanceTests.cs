using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Runtime;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Alone: a collection triggered by another test skews the per-thread allocation counter.
[CollectionDefinition(nameof(AmigaPerformanceTests), DisableParallelization = true)]
[Collection(nameof(AmigaPerformanceTests))]
public sealed class AmigaPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void PaulaSerialIdleMachineRunHasNoMaterialOverheadOrAllocations()
    {
        AmigaMachine withSerial = CreateIdleMachineWithSerial();
        Machine withoutSerial = CreateIdleMachineWithoutSerial();
        for (int warm = 0; warm < 3; warm++)
        {
            if ((warm & 1) == 0) { RunFrames(withSerial.Machine, 100); RunFrames(withoutSerial, 100); }
            else { RunFrames(withoutSerial, 100); RunFrames(withSerial.Machine, 100); }
        }
        long serialBest = long.MaxValue;
        long baselineBest = long.MaxValue;
        long bestPair = long.MaxValue;
        for (int pass = 0; pass < 7; pass++)
        {
            long serialTicks;
            long baselineTicks;
            if ((pass & 1) == 0)
            {
                serialTicks = MeasureOnce(withSerial.Machine, 500);
                baselineTicks = MeasureOnce(withoutSerial, 500);
            }
            else
            {
                baselineTicks = MeasureOnce(withoutSerial, 500);
                serialTicks = MeasureOnce(withSerial.Machine, 500);
            }
            if (serialTicks + baselineTicks < bestPair)
            {
                bestPair = serialTicks + baselineTicks;
                serialBest = serialTicks;
                baselineBest = baselineTicks;
            }
        }
        Assert.Equal(0, withSerial.Bus.Custom.PaulaSerial.Capture().ReceiveCount);
        Assert.True(serialBest <= baselineBest * 1.05, $"Idle serial path exceeded 5% overhead: {serialBest} vs {baselineBest} ticks in the best paired pass.");
        output.WriteLine($"Release best paired pass of 7: idle serial {Stopwatch.GetElapsedTime(0, serialBest).TotalMilliseconds:F3} ms; no serial device {Stopwatch.GetElapsedTime(0, baselineBest).TotalMilliseconds:F3} ms / 500 frames, 0 B allocated.");
    }

    // The standard window without scroll.
    [Theory]
    [InlineData((ushort)0x1000, 1)]
    [InlineData((ushort)0x5000, 5)]
    [InlineData((ushort)0xC000, 4)]
    public void DeniseBitplaneRenderBestOfFiveAllocatesZeroBytes(ushort control, int planes)
    {
        AmigaDenise denise = new(); byte[] ram = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, control);
        if ((control & 0x8000) != 0) { denise.WriteRegister(0x092, 0x3C); denise.WriteRegister(0x094, 0xD4); }
        for (int plane = 0; plane < planes; plane++) denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)(0x1000 + plane * 0x100));
        for (int i = 0; planes > 1 && i < ram.Length; i++) ram[i] = (byte)(i * 37 + (i >> 8)); // one plane stays blank: the old reference bench
        for (int warm = 0; warm < 3; warm++) RenderFrame(denise, ram);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 3; frame++) RenderFrame(denise, ram);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated); best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 3 rendered frames, standard window, {planes} plane(s), BPLCON0 {control:X4}, 0 B allocated.");
    }
    // Scroll on both nibbles, in every mode.
    [Theory]
    [InlineData((ushort)0x4400, 4, "dual playfield, 4 planes", (ushort)0x38)]
    [InlineData((ushort)0x6800, 6, "HAM, 6 planes", (ushort)0x38)]
    [InlineData((ushort)0x6800, 6, "HAM left-of-frame preroll", (ushort)0x18)]
    [InlineData((ushort)0x6000, 6, "EHB, 6 planes", (ushort)0x38)]
    [InlineData((ushort)0x5000, 5, "plain LoRes, 5 planes", (ushort)0x38)]
    [InlineData((ushort)0xC000, 4, "plain HiRes, 4 planes", (ushort)0x38)]
    public void DeniseScrolledBestOfFiveAllocatesZeroBytes(ushort control, int planes, string label, ushort fetchStart)
    {
        AmigaDenise denise = new(); byte[] ram = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, control); denise.WriteRegister(0x102, 0x0021);
        if (fetchStart != 0x38 || (control & 0x8000) != 0) { denise.WriteRegister(0x092, fetchStart); denise.WriteRegister(0x094, fetchStart == 0x18 ? (ushort)0xD8 : (ushort)0xD4); }
        for (int plane = 0; plane < planes; plane++)
        {
            denise.WriteRegister((ushort)(0x0E0 + plane * 4), 0);
            denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)(0x1000 + plane * 0x100));
        }
        for (int i = 0; i < ram.Length; i++) ram[i] = (byte)(i * 37 + (i >> 8));
        for (int warm = 0; warm < 3; warm++) RenderFrame(denise, ram);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 3; frame++) RenderFrame(denise, ram);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated); best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 3 rendered frames, {label} with scroll, 0 B allocated.");
    }

    // Eight armed sprites, overlapping, over five planes: the sprite compose, the overlay and the collisions on every line.
    [Theory]
        [InlineData((ushort)0x0000, "CLXCON 0: all plane values match")]
    [InlineData((ushort)0x0FFF, "collisions on, every plane enabled")]
    public void DeniseEightSpritesBestOfFiveAllocatesZeroBytes(ushort clxcon, string label)
    {
        AmigaDenise denise = new(); byte[] ram = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, 0x5000); denise.WriteRegister(0x098, clxcon);
        for (int plane = 0; plane < 5; plane++)
        {
            denise.WriteRegister((ushort)(0x0E0 + plane * 4), 0);
            denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)(0x1000 + plane * 0x100));
        }
        for (int i = 0; i < ram.Length; i++) ram[i] = (byte)(i * 37 + (i >> 8));
        for (int sprite = 0; sprite < 8; sprite++) // hand-armed: CTL 0 (no ATT), then DATA arms, DATB; positions overlap
        {
            denise.WriteRegister((ushort)(0x140 + 8 * sprite), (ushort)((0x2C << 8) | ((0x90 + 4 * sprite) >> 1)));
            denise.WriteRegister((ushort)(0x142 + 8 * sprite), 0);
            denise.WriteRegister((ushort)(0x146 + 8 * sprite), 0x5A5A);
            denise.WriteRegister((ushort)(0x144 + 8 * sprite), 0xA5A5);
        }
        for (int warm = 0; warm < 3; warm++) RenderFrame(denise, ram);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 3; frame++) RenderFrame(denise, ram);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated); best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 3 rendered frames, 8 sprites armed, 5 planes, {label}, 0 B allocated.");
    }

    [Fact]
    public void ClockFramesWithCopperWaitingBestOfFiveAllocatesZeroBytes()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        machine.Bus.ChipRam[0x1000] = 0xFF; machine.Bus.ChipRam[0x1001] = 0xFF; machine.Bus.ChipRam[0x1002] = 0xFF; machine.Bus.ChipRam[0x1003] = 0xFE;
        WriteCustom(machine, 0x080, 0); WriteCustom(machine, 0x082, 0x1000); WriteCustom(machine, 0x088, 0);
        WriteCustom(machine, AmigaCustomChips.DmaconOffset, 0x8380);
        for (int warm = 0; warm < 3; warm++) AdvanceFrames(machine, 10);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            AdvanceFrames(machine, 100);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated); best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 100 frames, 0 B allocated.");
    }
    [Fact]
    public void BlitterBlitsBestOfFiveAllocatesZeroBytes()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        for (int i = 0; i < machine.Bus.ChipRam.Length; i++) machine.Bus.ChipRam[i] = (byte)(i * 37 + (i >> 8));
        WriteCustom(machine, AmigaCustomChips.DmaconOffset, 0x8240);
        for (int warm = 0; warm < 3; warm++) BlitBatch(machine, 20);
        const int blitsPerPass = 20;
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long ticks = BlitBatch(machine, blitsPerPass);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, ticks);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds / blitsPerPass * 1000:F1} us per blit (4096 words, USEA/B/C/D, minterm XOR3, inclusive fill), 0 B allocated.");
    }

    [Fact]
    public void FloppyRotationWithDiskDmaBestOfFiveAllocatesZeroBytes()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        machine.Bus.Floppy.Insert(0, new byte[AmigaFloppy.ImageBytes], writeProtected: false);
        machine.Bus.WriteByte(0xBFD100, 0xFF, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xBFD300, 0xFF, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xBFD100, 0x77, M68kFunctionCode.SupervisorData); // DF0 selected, motor on
        WriteCustom(machine, AmigaCustomChips.DmaconOffset, 0x8210);
        SetPointer(machine, 0x020, 0x4000);
        for (int warm = 0; warm < 3; warm++) { ArmDisk(machine); AdvanceFrames(machine, 10); }
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            ArmDisk(machine);
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            AdvanceFrames(machine, 100);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated); best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 100 frames with the motor on and a 16383 word read DMA (first 2.6 frames), 0 B allocated.");
    }
    // DSKLEN written twice (DMAEN, 16383 words): the read DMA runs from the head position.
    private static void ArmDisk(AmigaMachine machine) { WriteCustom(machine, 0x024, 0xBFFF); WriteCustom(machine, 0x024, 0xBFFF); }

    // Times only the register writes that start each blit (the blit runs when BLTSIZE is written); the wait for BBUSY is outside the timer.
    private static long BlitBatch(AmigaMachine machine, int count)
    {
        long ticks = 0;
        for (int blit = 0; blit < count; blit++)
        {
            long start = Stopwatch.GetTimestamp();
            WriteCustom(machine, 0x040, 0x0F96); // ASH 0, USEA/USEB/USEC/USED, LF XOR3
            WriteCustom(machine, 0x042, 0x0008); // inclusive fill
            WriteCustom(machine, 0x044, 0xFFFF); WriteCustom(machine, 0x046, 0xFFFF);
            SetPointer(machine, 0x050, 0x1000); SetPointer(machine, 0x04C, 0x6000);
            SetPointer(machine, 0x048, 0xB000); SetPointer(machine, 0x054, 0x10000);
            WriteCustom(machine, 0x058, 0x4010); // 256 rows of 16 words
            ticks += Stopwatch.GetTimestamp() - start;
            for (int i = 0; i < 100_000 && machine.Bus.Custom.Blitter.Busy; i++) machine.Clock.Advance(64);
        }
        return ticks;
    }
    private static void SetPointer(AmigaMachine machine, ushort register, uint address)
    {
        WriteCustom(machine, register, (ushort)(address >> 16));
        WriteCustom(machine, (ushort)(register + 2), (ushort)address);
    }

    private static void AdvanceFrames(AmigaMachine machine, int frames)
    { for (int frame = 0; frame < frames; frame++) machine.Clock.Advance(AmigaProfile.FrameCycles); }
    private static void WriteCustom(AmigaMachine machine, ushort register, ushort value) =>
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + register, value, M68kFunctionCode.SupervisorData);

    private static void RenderFrame(AmigaDenise denise, byte[] ram)
    { for (int line = 0; line < AmigaProfile.PictureLines; line++) denise.RenderScanline(ram, line); }

    private static Machine CreateIdleMachineWithoutSerial()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Bus.Custom.Paula.Serial = null;
        return machine.Machine;
    }

    private static AmigaMachine CreateIdleMachineWithSerial()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        return AmigaMachine.Create(AmigaProfile.All[0], rom);
    }

    private static long MeasureOnce(Machine machine, int frames)
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        RunFrames(machine, frames);
        long elapsed = Stopwatch.GetTimestamp() - start;
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
        return elapsed;
    }

    [Fact]
    public void ClockFramesWithMidLineSplitsBestOfFiveAllocatesZeroBytes()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        byte[] ram = machine.Bus.ChipRam;
        int at = 0x1000;
        for (int line = 0x2C; line < 0x100; line++)
        {
            WriteCopperWord(ram, ref at, (ushort)((line << 8) | 0x01)); WriteCopperWord(ram, ref at, 0xFFFE);
            WriteCopperWord(ram, ref at, 0x0180); WriteCopperWord(ram, ref at, 0x0F00);
            WriteCopperWord(ram, ref at, (ushort)((line << 8) | 0x91)); WriteCopperWord(ram, ref at, 0xFFFE);
            WriteCopperWord(ram, ref at, 0x0180); WriteCopperWord(ram, ref at, 0x00F0);
        }
        WriteCopperWord(ram, ref at, 0xFFFF); WriteCopperWord(ram, ref at, 0xFFFE);
        WriteCustom(machine, 0x080, 0); WriteCustom(machine, 0x082, 0x1000); WriteCustom(machine, 0x088, 0);
        WriteCustom(machine, AmigaCustomChips.DmaconOffset, 0x8380);
        for (int warm = 0; warm < 3; warm++) AdvanceFrames(machine, 5);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            AdvanceFrames(machine, 20);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated); best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 20 frames with 212 mid-line splits/frame, 0 B allocated.");
    }

    [Theory]
    [InlineData((ushort)0x0210, 8, "AGA 8-plane LoRes", (ushort)0x0003)]
    [InlineData((ushort)0x8210, 8, "AGA 8-plane HiRes", (ushort)0x0003)]
    [InlineData((ushort)0x0A10, 8, "AGA HAM8 LoRes", (ushort)0x0003)]
    [InlineData((ushort)0x8A10, 8, "AGA HAM8 HiRes", (ushort)0x0003)]
    [InlineData((ushort)0x0610, 8, "AGA 8-plane Dual Playfield", (ushort)0x0003)]
    public void DeniseAgaEightPlaneAndHam8BestOfFiveAllocatesZeroBytes(ushort control, int planes, string label, ushort fmode)
    {
        byte[] rom = new byte[512 * 1024];
        var profile = new AmigaProfile("amiga-aga-perf", "Perf_Aga", 0, 7_093_790, 2048 * 1024, AmigaChipset.Aga);
        AmigaDenise denise = AmigaMachine.Create(profile, rom).Bus.Custom.Denise;
        byte[] ram = new byte[AmigaProfile.ChipRamBytes];
        denise.WriteRegister(0x100, control);
        denise.WriteRegister(0x1FC, fmode);
        if ((control & 0x8000) != 0) { denise.WriteRegister(0x092, 0x3C); denise.WriteRegister(0x094, 0xD4); }
        for (int plane = 0; plane < planes; plane++)
        {
            denise.WriteRegister((ushort)(0x0E0 + plane * 4), 0);
            denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)(0x1000 + plane * 0x100));
        }
        for (int i = 0; i < ram.Length; i++) ram[i] = (byte)(i * 37 + (i >> 8));
        for (int warm = 0; warm < 3; warm++) RenderFrame(denise, ram);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 3; frame++) RenderFrame(denise, ram);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated); best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 3 rendered frames, {label}, 0 B allocated.");
    }

    private static void WriteCopperWord(byte[] ram, ref int address, ushort value)
    {
        ram[address++] = (byte)(value >> 8);
        ram[address++] = (byte)value;
    }

    private static void RunFrames(Machine machine, int frames)
    { for (int frame = 0; frame < frames; frame++) machine.Run(AmigaProfile.FrameCycles, CancellationToken.None); }
}
