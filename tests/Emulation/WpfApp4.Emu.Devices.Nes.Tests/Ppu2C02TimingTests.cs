using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>
/// PPU timing and status registers. Positions are counted from power on: the PPU starts at (0,0) at clock 0 and
/// dot n is executed at clock n * PpuDivisor, so "at (s,d)" means RunTo(((s * 341) + d) * divisor).
/// Reference: nesdev wiki "PPU frame timing", "PPU registers", "NMI", "PPU power up state".
/// </summary>
public sealed class Ppu2C02TimingTests
{
    private const long NtscFrame0Dots = 341 * 262;

    private static INesMapper CreateMapper() => NesMapperFactory.Create(
        new NesCartridge(0, 0, new byte[16 * 1024], [], 0, 0, 8 * 1024, 0, NesMirroring.Horizontal, false, false, 0, 0));

    private static Ppu2C02 Create(NesRegionTiming timing) => new(timing, CreateMapper());

    private static long Clock(NesRegionTiming timing, long dots) => dots * timing.PpuDivisor;

    private static void RunToDot(Ppu2C02 ppu, long dots) => ppu.RunTo(Clock(ppu.Timing, dots));

    /// <summary>Position in frame 0 (even, rendering off): dot index counted from the start of the frame.</summary>
    private static long InFrame(int scanline, int dot, long frameStartDot = 0) => frameStartDot + (scanline * 341L) + dot;

    /// <summary>Past warm-up and into the last line of frame 0, with NMI enabled and rendering off; frame 1 starts at <see cref="NtscFrame0Dots"/>.</summary>
    private static Ppu2C02 CreateWithNmiEnabledAfterWarmup()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        long warmupEnd = (long)NesRegionTiming.Ntsc.WarmupCpuCycles * NesRegionTiming.Ntsc.CpuDivisor;
        ppu.RunTo(warmupEnd + 100);
        ppu.WriteRegister(0, 0x80);
        return ppu;
    }

    private static bool VblankReads(long dotsFromStart)
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        RunToDot(ppu, dotsFromStart);
        return (ppu.ReadRegister(2) & 0x80) != 0;
    }

    [Fact]
    public void Power_On_Starts_At_Scanline_0_Dot_0_And_First_Dot_Comes_One_Divisor_Later()
    {
        var ppu = Create(NesRegionTiming.Ntsc);

        Assert.Equal(0, ppu.Scanline);
        Assert.Equal(0, ppu.Dot);

        ppu.RunTo(3);
        Assert.Equal(0, ppu.Dot);
        ppu.RunTo(4);
        Assert.Equal(1, ppu.Dot);
        ppu.RunTo(84); // seven CPU cycles: 21 dots, as in the PPU column of nestest.log
        Assert.Equal(0, ppu.Scanline);
        Assert.Equal(21, ppu.Dot);
    }

    [Fact]
    public void Vblank_Set_At_Scanline_241_Dot_1()
    {
        Assert.False(VblankReads(InFrame(241, 0)));
        Assert.True(VblankReads(InFrame(241, 1)));
        Assert.True(VblankReads(InFrame(250, 100)));
    }

    [Fact]
    public void Vblank_Cleared_At_Prerender_Dot_1()
    {
        Assert.True(VblankReads(InFrame(261, 0)));
        Assert.False(VblankReads(InFrame(261, 1)));
    }

    [Fact]
    public void Reading_2002_Clears_Vblank_Flag()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        RunToDot(ppu, InFrame(245, 0));

        Assert.NotEqual(0, ppu.ReadRegister(2) & 0x80);
        Assert.Equal(0, ppu.ReadRegister(2) & 0x80);
    }

    private static long CountFrameDots(Ppu2C02 ppu, long maxDots = 400_000)
    {
        // Dots between two FrameCount changes, stepping one dot at a time.
        long clock = ppu.Clock;
        long frame = ppu.FrameCount;
        long lastChange = -1;
        for (long i = 0; i < maxDots; i++)
        {
            clock += ppu.Timing.PpuDivisor;
            ppu.RunTo(clock);
            if (ppu.FrameCount != frame)
            {
                if (lastChange >= 0)
                {
                    return i - lastChange;
                }

                lastChange = i;
                frame = ppu.FrameCount;
            }
        }

        throw new InvalidOperationException("Frame did not complete.");
    }

    [Fact]
    public void Frame_Has_89342_Dots_When_Rendering_Disabled()
    {
        var ppu = Create(NesRegionTiming.Ntsc);

        Assert.Equal(89_342, CountFrameDots(ppu));
        Assert.Equal(89_342, CountFrameDots(ppu));
        Assert.False(ppu.RenderingEnabled);
    }

    [Fact]
    public void Odd_Frame_Has_89341_Dots_When_Rendering_Enabled()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        // Rendering is switched on once warm-up has ended, at the end of frame 0.
        long warmupEnd = (long)NesRegionTiming.Ntsc.WarmupCpuCycles * NesRegionTiming.Ntsc.CpuDivisor;
        ppu.RunTo(warmupEnd + 100);
        ppu.WriteRegister(1, 0x08);
        Assert.True(ppu.RenderingEnabled);
        Assert.Equal(0, ppu.FrameCount);

        // Frame 1 is odd and short, frame 2 is even and normal, frame 3 is odd and short again.
        var lengths = new List<long>();
        long clock = ppu.Clock;
        long frame = ppu.FrameCount;
        long frameStart = clock / 4;
        while (lengths.Count < 3)
        {
            clock += 4;
            ppu.RunTo(clock);
            if (ppu.FrameCount != frame)
            {
                long now = clock / 4;
                lengths.Add(now - frameStart);
                frameStart = now;
                frame = ppu.FrameCount;
            }
        }

        // lengths[0] is the rest of frame 0; [1] frame 1 (odd, skipped), [2] frame 2 (even).
        Assert.Equal(89_341, lengths[1]);
        Assert.Equal(89_342, lengths[2]);
        Assert.Equal(3, ppu.FrameCount);
        Assert.True(ppu.OddFrame);
    }

    [Fact]
    public void Pal_Frame_Has_106392_Dots_And_No_Odd_Skip()
    {
        var ppu = Create(NesRegionTiming.Pal);
        long warmupEnd = (long)NesRegionTiming.Pal.WarmupCpuCycles * NesRegionTiming.Pal.CpuDivisor;
        ppu.RunTo(warmupEnd + 100);
        ppu.WriteRegister(1, 0x08);

        Assert.Equal(106_392, CountFrameDots(ppu, 500_000));
        Assert.Equal(106_392, CountFrameDots(ppu, 500_000));
    }

    [Fact]
    public void Read_2002_On_Set_Dot_Returns_Clear_And_Suppresses_Nmi()
    {
        var ppu = CreateWithNmiEnabledAfterWarmup();
        RunToDot(ppu, InFrame(241, 0, NtscFrame0Dots));
        Assert.False(ppu.NmiLine);

        // Read on the dot VBL is set: flag reads clear and is never set for this frame, so no NMI.
        Assert.Equal(0, ppu.ReadRegister(2) & 0x80);
        for (int dot = 1; dot <= 400; dot++)
        {
            RunToDot(ppu, InFrame(241, 0, NtscFrame0Dots) + dot);
            Assert.False(ppu.NmiLine);
        }

        Assert.Equal(0, ppu.ReadRegister(2) & 0x80);
    }

    [Fact]
    public void Read_2002_One_Dot_Before_Set_Is_Normal()
    {
        var ppu = CreateWithNmiEnabledAfterWarmup();
        RunToDot(ppu, InFrame(240, 340, NtscFrame0Dots));

        Assert.Equal(0, ppu.ReadRegister(2) & 0x80);
        RunToDot(ppu, InFrame(241, 5, NtscFrame0Dots));

        Assert.True(ppu.NmiLine);
        Assert.NotEqual(0, ppu.ReadRegister(2) & 0x80);
    }

    [Fact]
    public void Read_2002_One_Dot_Later_Returns_Set_But_Suppresses_Nmi()
    {
        var ppu = CreateWithNmiEnabledAfterWarmup();
        RunToDot(ppu, InFrame(241, 1, NtscFrame0Dots));

        Assert.NotEqual(0, ppu.ReadRegister(2) & 0x80);
        for (int dot = 2; dot <= 400; dot++)
        {
            RunToDot(ppu, InFrame(241, 0, NtscFrame0Dots) + dot);
            Assert.False(ppu.NmiLine);
        }
    }

    [Fact]
    public void Read_2002_Two_Dots_Later_Is_Normal_And_Nmi_Was_Asserted()
    {
        var ppu = CreateWithNmiEnabledAfterWarmup();
        RunToDot(ppu, InFrame(241, 3, NtscFrame0Dots));

        Assert.True(ppu.NmiLine);
        Assert.NotEqual(0, ppu.ReadRegister(2) & 0x80);
        Assert.False(ppu.NmiLine); // the read clears the flag and with it the line
    }

    [Fact]
    public void Write_2000_Nmi_Enable_During_Vblank_Raises_Nmi_Edge()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        long warmupEnd = (long)NesRegionTiming.Ntsc.WarmupCpuCycles * NesRegionTiming.Ntsc.CpuDivisor;
        ppu.RunTo(warmupEnd + 100);
        RunToDot(ppu, InFrame(241, 10, NtscFrame0Dots));
        Assert.False(ppu.NmiLine);

        ppu.WriteRegister(0, 0x80);
        Assert.True(ppu.NmiLine); // rising edge while the flag is set

        ppu.WriteRegister(0, 0x00);
        Assert.False(ppu.NmiLine);

        ppu.WriteRegister(0, 0x80); // enabling again gives another edge
        Assert.True(ppu.NmiLine);
    }

    [Fact]
    public void Nmi_Line_Drops_When_Vblank_Ends()
    {
        var ppu = CreateWithNmiEnabledAfterWarmup();
        RunToDot(ppu, InFrame(250, 0, NtscFrame0Dots));
        Assert.True(ppu.NmiLine);

        RunToDot(ppu, InFrame(261, 0, NtscFrame0Dots));
        Assert.True(ppu.NmiLine);
        RunToDot(ppu, InFrame(261, 1, NtscFrame0Dots));
        Assert.False(ppu.NmiLine);
    }

    [Fact]
    public void Registers_Ignored_During_Warmup()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        long warmupEnd = (long)NesRegionTiming.Ntsc.WarmupCpuCycles * NesRegionTiming.Ntsc.CpuDivisor;

        // Frame 0 sets VBL before the warm-up is over (scanline 241 = 27394 CPU cycles < 29658).
        ppu.RunTo(Clock(NesRegionTiming.Ntsc, InFrame(245, 0)));
        ppu.WriteRegister(0, 0x80);
        ppu.WriteRegister(1, 0x08);
        Assert.False(ppu.NmiLine);
        Assert.False(ppu.RenderingEnabled);

        // After the warm-up the same writes work.
        ppu.RunTo(warmupEnd);
        ppu.WriteRegister(1, 0x08);
        Assert.True(ppu.RenderingEnabled);
        ppu.WriteRegister(1, 0x00);
        ppu.WriteRegister(0, 0x80);
        RunToDot(ppu, InFrame(245, 0, NtscFrame0Dots));
        Assert.True(ppu.NmiLine);
    }

    [Fact]
    public void Registers_Still_Ignored_One_Cycle_Before_Warmup_End()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        long warmupEnd = (long)NesRegionTiming.Ntsc.WarmupCpuCycles * NesRegionTiming.Ntsc.CpuDivisor;

        ppu.RunTo(warmupEnd - 1);
        ppu.WriteRegister(1, 0x18);
        Assert.False(ppu.RenderingEnabled);
    }

    [Fact]
    public void Reset_Keeps_Oam_And_Ram_And_Rewarmups_Ppu()
    {
        var mapper = CreateMapper();
        var ppu = new Ppu2C02(NesRegionTiming.Ntsc, mapper);
        long warmup = (long)NesRegionTiming.Ntsc.WarmupCpuCycles * NesRegionTiming.Ntsc.CpuDivisor;
        mapper.PpuWrite(0x2005, 0x77); // nametable RAM
        ppu.RunTo(warmup + 100);
        ppu.WriteRegister(3, 5);
        ppu.WriteRegister(4, 0xAB);
        ppu.WriteRegister(0, 0x80);
        ppu.WriteRegister(1, 0x18);
        Assert.True(ppu.RenderingEnabled);

        ppu.Reset();

        // Control and mask are cleared, memory is untouched.
        Assert.False(ppu.RenderingEnabled);
        Assert.False(ppu.NmiLine);
        Assert.Equal(0xAB, ppu.Oam[5]);
        Assert.Equal(0x77, mapper.PpuRead(0x2005));

        // The warm-up starts again: writes are ignored for WarmupCpuCycles CPU cycles after the reset.
        long resetClock = ppu.Clock;
        ppu.WriteRegister(1, 0x18);
        Assert.False(ppu.RenderingEnabled);
        ppu.RunTo(resetClock + warmup - 1);
        ppu.WriteRegister(1, 0x18);
        Assert.False(ppu.RenderingEnabled);
        ppu.RunTo(resetClock + warmup);
        ppu.WriteRegister(1, 0x18);
        Assert.True(ppu.RenderingEnabled);
    }

    [Fact]
    public void Power_On_Warmup_Counts_From_Power_On_And_Phase_Shifts_The_Dot_Grid()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        ppu.RunTo(1000);
        ppu.PowerOn(2);
        long start = ppu.Clock;

        ppu.RunTo(start + 1); // grid shifted by 2: dots at start + 2 + 4k
        Assert.Equal(0, ppu.Dot);
        ppu.RunTo(start + 2);
        Assert.Equal(0, ppu.Dot);
        ppu.RunTo(start + 6);
        Assert.Equal(1, ppu.Dot);
    }

    [Fact]
    public void Ppu_Open_Bus_Decays()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        long second = NesRegionTiming.Ntsc.MasterClockHz;

        // A write loads the whole data latch, also to a register that is ignored or does nothing ($2003 is OAM address).
        ppu.WriteRegister(3, 0xFF);
        Assert.Equal(0xFF, ppu.ReadRegister(0)); // write-only register: the latch comes back
        ppu.RunTo(second / 2);
        Assert.Equal(0xFF, ppu.ReadRegister(5));

        // Reading $2002 with VBL set drives bit 7 only (and refreshes it), bits 6 and 5 are driven low.
        long frameClocks = NesRegionTiming.Ntsc.MasterClocksPerFrame;
        long frames = (second * 6 / 10) / frameClocks;
        ppu.RunTo(frames * frameClocks + Clock(NesRegionTiming.Ntsc, InFrame(241, 5)));
        Assert.Equal(0x80 | 0x1F, ppu.ReadRegister(2)); // low five bits still held by the latch

        // 1.2 s after the write: everything that was not refreshed has decayed, bit 7 was refreshed 0.6 s ago.
        ppu.RunTo(second * 12 / 10);
        Assert.Equal(0x80, ppu.ReadRegister(1));
        ppu.RunTo(second * 20 / 10);
        Assert.Equal(0x00, ppu.ReadRegister(1));
    }

    [Fact]
    public void Read_2002_Takes_Low_Five_Bits_From_The_Latch()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        ppu.WriteRegister(3, 0x15);
        ppu.RunTo(Clock(NesRegionTiming.Ntsc, InFrame(100, 0)));

        Assert.Equal(0x15, ppu.ReadRegister(2));
    }

    [Fact]
    public void Read_2004_Returns_Oam_At_Address_And_Drives_The_Latch()
    {
        var ppu = Create(NesRegionTiming.Ntsc);
        ppu.WriteRegister(3, 0x10);
        ppu.WriteRegister(4, 0xC3); // OAMADDR advances to $11
        ppu.WriteRegister(3, 0x10);

        Assert.Equal(0xC3, ppu.ReadRegister(4));
        Assert.Equal(0xC3, ppu.ReadRegister(1)); // latch holds the driven value
    }
}
