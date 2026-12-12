using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

public sealed class NesRegionTimingTests
{
    [Fact]
    public void Ntsc_CpuClock_Is_MasterOver12()
    {
        var ntsc = NesRegionTiming.Ntsc;

        Assert.Equal(21_477_272L, ntsc.MasterClockHz);
        Assert.Equal(1_789_773, ntsc.CpuClockHz);
    }

    [Fact]
    public void Ntsc_Has_262_Scanlines_Prerender_261_Vblank_241()
    {
        var ntsc = NesRegionTiming.Ntsc;

        Assert.Equal(262, ntsc.Scanlines);
        Assert.Equal(261, ntsc.PreRenderLine);
        Assert.Equal(241, ntsc.VblankLine);
    }

    [Fact]
    public void Pal_Has_312_Scanlines_Prerender_311_Vblank_241_NoOddSkip()
    {
        var pal = NesRegionTiming.Pal;

        Assert.Equal(312, pal.Scanlines);
        Assert.Equal(311, pal.PreRenderLine);
        Assert.Equal(241, pal.VblankLine);
        Assert.False(pal.OddFrameDotSkip);
        Assert.Equal(26_601_712L, pal.MasterClockHz);
        Assert.Equal(16, pal.CpuDivisor);
        Assert.Equal(5, pal.PpuDivisor);
    }

    [Fact]
    public void Ntsc_Master_Clocks_Per_Frame_Is_357368()
    {
        // 262 lines x 341 dots x 4 master clocks per dot
        Assert.Equal(357_368L, NesRegionTiming.Ntsc.MasterClocksPerFrame);
    }

    [Fact]
    public void Warmup_Ntsc_29658_Pal_33132()
    {
        Assert.Equal(29_658, NesRegionTiming.Ntsc.WarmupCpuCycles);
        Assert.Equal(33_132, NesRegionTiming.Pal.WarmupCpuCycles);
    }

    [Fact]
    public void Apu_Tables_Follow_A_Region_Field_Not_The_Cpu_Divisor()
    {
        Assert.False(NesRegionTiming.Ntsc.PalApuTables);
        Assert.True(NesRegionTiming.Pal.PalApuTables);

        // A PAL-clocked console with the 2A03 tables (the Dendy, stage 3): the frame interrupt of the 4-step sequence comes at the NTSC
        // cycle (about 29829 CPU cycles after the counter restarts), where the 2A07 needs about 33253.
        var mapper = new NullMapper();
        var dendy = new Apu2A03(NesRegionTiming.Pal with { PalApuTables = false }, mapper);
        var pal = new Apu2A03(NesRegionTiming.Pal, mapper);
        for (int cycle = 0; cycle < 29_832; cycle++)
        {
            dendy.ClockCpuCycle();
            pal.ClockCpuCycle();
        }

        Assert.True(dendy.IrqLine);
        Assert.False(pal.IrqLine);
    }
}
