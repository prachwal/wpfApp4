using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Chips.C64.VicII;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Cia6526;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Devices.VicII;
using WpfApp4.Emu.Machines.C64;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>
/// Liczby PAL/NTSC są w kilku projektach (Devices, Chips.C64, Music, Machines); <see cref="C64RegionTiming"/> jest ich źródłem,
/// a ten test pilnuje, żeby żadna kopia się nie rozjechała.
/// </summary>
public sealed class C64RegionTimingTests
{
    [Fact]
    public void Timing_ShouldHoldTheKnownPalAndNtscNumbers()
    {
        Assert.Equal((985_248, 63, 312, 50, 19_656), (C64RegionTiming.Pal.ClockHz, C64RegionTiming.Pal.CyclesPerLine, C64RegionTiming.Pal.LinesPerFrame, C64RegionTiming.Pal.TodInputHz, C64RegionTiming.Pal.FrameCycles));
        Assert.Equal((1_022_727, 65, 263, 60, 17_095), (C64RegionTiming.Ntsc.ClockHz, C64RegionTiming.Ntsc.CyclesPerLine, C64RegionTiming.Ntsc.LinesPerFrame, C64RegionTiming.Ntsc.TodInputHz, C64RegionTiming.Ntsc.FrameCycles));
        Assert.Same(C64RegionTiming.Pal, C64RegionTiming.For(ntsc: false));
        Assert.Same(C64RegionTiming.Ntsc, C64RegionTiming.For(ntsc: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryCopyOfTheNumbers_ShouldAgreeWithTheTiming(bool ntsc)
    {
        var timing = C64RegionTiming.For(ntsc);
        var profile = ntsc ? C64RegionProfile.Ntsc : C64RegionProfile.Pal;
        var vic = ntsc ? C64VicIITimingProfile.Ntsc6567R8 : C64VicIITimingProfile.Pal6569;

        Assert.Equal(timing.ClockHz, ntsc ? C64Machine.NtscClockHz : C64Machine.PalClockHz);
        Assert.Equal(timing.ClockHz, (int)(ntsc ? Mos6581Sid.NtscClockHz : Mos6581Sid.PalClockHz));
        Assert.Equal(timing.ClockHz, ntsc ? C64Cia.NtscClockHz : C64Cia.PalClockHz);
        if (!ntsc) Assert.Equal(Cia6526.PalClockHz, timing.ClockHz);
        Assert.Equal((timing.CyclesPerLine, timing.LinesPerFrame), ntsc ? (VicII.NtscCyclesPerLine, VicII.NtscRasterLines) : (VicII.CyclesPerLine, VicII.PalRasterLines));
        Assert.Equal((timing.CyclesPerLine, timing.LinesPerFrame, timing.FrameCycles), (vic.CyclesPerLine, vic.LinesPerFrame, vic.TotalCyclesPerFrame));
        Assert.Equal((timing.ClockHz, timing.TodInputHz, timing.FrameCycles), (profile.ClockHz, profile.TodInputHz, profile.FrameCycles));
    }
}
