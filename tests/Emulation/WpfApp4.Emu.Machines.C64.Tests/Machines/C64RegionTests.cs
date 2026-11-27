using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Emu.Devices;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>Centralny wybór PAL/NTSC (C64RegionProfile) oraz zgodność z nim obu maszyn (cyklowej i legacy), magistrali i geometrii obrazu.</summary>
public sealed class C64RegionTests
{
    public static TheoryData<TvStandard, bool> RegionsAndMachines => new()
    {
        { TvStandard.Pal, true }, { TvStandard.Pal, false }, { TvStandard.Ntsc, true }, { TvStandard.Ntsc, false },
    };

    private static BuiltMachine BuildMachine(TvStandard region, bool cycle) =>
        cycle ? C64CycleMachine.Create(C64Machine.CreateTestRoms(), region: region) : C64Machine.Create(C64Machine.CreateTestRoms(), region);

    private static Machine Build(TvStandard region, bool cycle) => BuildMachine(region, cycle).Machine;

    [Theory]
    [InlineData(TvStandard.Pal, 985_248, 50, 63, 312, 272)]
    [InlineData(TvStandard.Ntsc, 1_022_727, 60, 65, 263, 235)]
    public void Profile_ShouldDescribeEachStandard(TvStandard standard, int clockHz, int todHz, int cycles, int lines, int visibleHeight)
    {
        var profile = C64RegionProfile.For(standard);

        Assert.Equal(standard, profile.Standard);
        Assert.Equal(clockHz, profile.ClockHz);
        Assert.Equal(todHz, profile.TodInputHz);
        Assert.Equal(cycles, profile.CyclesPerLine);
        Assert.Equal(lines, profile.LinesPerFrame);
        Assert.Equal(cycles * lines, profile.FrameCycles);
        Assert.Equal(384, C64RegionProfile.VisibleWidth);
        Assert.Equal(visibleHeight, profile.VisibleHeight);
    }

    [Theory]
    [InlineData(985_248L, TvStandard.Pal)]
    [InlineData(1_022_727L, TvStandard.Ntsc)]
    public void FromClockHz_ShouldMapKnownClocks(long clockHz, TvStandard expected) =>
        Assert.Same(C64RegionProfile.For(expected), C64RegionProfile.FromClockHz(clockHz));

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(1_000_000L)]
    public void FromClockHz_ShouldReturnNullForUnknownClock(long? clockHz) => Assert.Null(C64RegionProfile.FromClockHz(clockHz));

    [Fact]
    public void Resolve_ShouldPreferSelectedClockThenProfileOptionThenPal()
    {
        Assert.Equal(TvStandard.Ntsc, C64RegionProfile.Resolve(1_022_727, "pal", 985_248, "c64").Standard); // zegar z panelu wygrywa
        Assert.Equal(TvStandard.Pal, C64RegionProfile.Resolve(985_248, "ntsc", 1_022_727, "c64").Standard);
        Assert.Equal(TvStandard.Ntsc, C64RegionProfile.Resolve(null, "NTSC", 1_022_727, "c64").Standard);
        Assert.Equal(TvStandard.Pal, C64RegionProfile.Resolve(null, null, 985_248, "c64").Standard);
        Assert.Equal(TvStandard.Pal, C64RegionProfile.Resolve(0, "pal", 985_248, "c64").Standard); // nieznany zegar: opcja profilu
    }

    [Fact]
    public void Resolve_ShouldRejectUnknownRegionAndMismatchedProfileClock()
    {
        Assert.Throws<ProfileException>(() => C64RegionProfile.Resolve(null, "secam", 985_248, "c64"));
        Assert.Throws<ProfileException>(() => C64RegionProfile.Resolve(null, "ntsc", 985_248, "c64")); // CpuClockHz nie pasuje do regionu
    }

    [Theory]
    [MemberData(nameof(RegionsAndMachines))]
    public void Machine_ShouldUseProfileClock(TvStandard region, bool cycle) =>
        Assert.Equal(C64RegionProfile.For(region).ClockHz, Build(region, cycle).Timing.CpuClockHz);

    [Theory]
    [MemberData(nameof(RegionsAndMachines))]
    public void RasterSize_ShouldMatchGeometryUsedByTheDisplay(TvStandard region, bool cycle)
    {
        var display = Assert.IsAssignableFrom<IC64MachineDisplay>(Build(region, cycle).Bus);

        // jeden rozmiar w maszynie, w profilu i w renderze UI (inaczej UI odrzuca raster z duszkami i bitmapą)
        Assert.Equal((C64RegionProfile.VisibleWidth, C64RegionProfile.For(region).VisibleHeight), display.RasterSize);
        Assert.Equal(C64Geometry.RasterSize(region), display.RasterSize);
    }

    [Theory]
    [MemberData(nameof(RegionsAndMachines))]
    public void RasterCounter_ShouldWrapAtProfileLinesPerFrame(TvStandard region, bool cycle)
    {
        var machine = Build(region, cycle);
        var profile = C64RegionProfile.For(region);
        var maxLine = 0;
        for (var step = 0; step < 3 * profile.FrameCycles / 61; step++)
        {
            machine.Run(61, CancellationToken.None);
            maxLine = Math.Max(maxLine, machine.Bus.Read(0xD012) | ((machine.Bus.Read(0xD011) & 0x80) << 1));
        }

        Assert.Equal(profile.LinesPerFrame - 1, maxLine);
    }

    [Theory]
    [MemberData(nameof(RegionsAndMachines))]
    public void FrameRate_ShouldMatchProfileFrameCycles(TvStandard region, bool cycle)
    {
        var built = BuildMachine(region, cycle);
        var machine = built.Machine;
        var profile = C64RegionProfile.For(region);
        // legacy liczy klatki w VIC, cyklowa publikuje je przez magistralę
        long Frames() => cycle ? ((IMachineDisplay)machine.Bus).FrameVersion : ((WpfApp4.Emu.Devices.VicII.VicII)built.Devices["vic"]).FrameCount;
        machine.Run(2 * profile.FrameCycles, CancellationToken.None);
        var before = Frames();

        machine.Run(20 * profile.FrameCycles, CancellationToken.None);

        // przy złej normie (np. PAL w NTSC) wyszłoby ok. 17-18 albo 23-24 klatki
        Assert.InRange(Frames() - before, 19, 21);
    }

    [Theory]
    [InlineData(TvStandard.Pal)]
    [InlineData(TvStandard.Ntsc)]
    public void LightPen_ShouldAcceptExactlyTheVisibleLines(TvStandard region)
    {
        var height = C64RegionProfile.For(region).VisibleHeight;
        IC64LightPenInput NewPen() => Assert.IsAssignableFrom<IC64LightPenInput>(C64CycleMachine.Create(C64Machine.CreateTestRoms(), region: region).Machine.Bus);

        Assert.True(NewPen().TriggerLightPenAtVisiblePixel(0, height - 1));
        Assert.False(NewPen().TriggerLightPenAtVisiblePixel(0, height)); // osobna maszyna: zatrzask pióra działa raz na klatkę
    }

    // --- NTSC z wcześniejszą rewizją VIC-II 6567R56A (wybór w UI: "Układ VIC-II") ---

    private static BuiltMachine BuildR56A() =>
        C64CycleMachine.Create(C64Machine.CreateTestRoms(), region: TvStandard.Ntsc, vicRevision: C64VicRevision.Ntsc6567R56A);

    [Fact]
    public void R56A_ShouldDescribeTheEarlyNtscChip()
    {
        var profile = C64RegionProfile.For(TvStandard.Ntsc, C64VicRevision.Ntsc6567R56A);

        Assert.Equal(TvStandard.Ntsc, profile.Standard);
        Assert.Equal(C64VicRevision.Ntsc6567R56A, profile.Revision);
        Assert.Equal(1_022_727, profile.ClockHz);
        Assert.Equal(60, profile.TodInputHz);
        Assert.Equal((64, 262, 64 * 262), (profile.CyclesPerLine, profile.LinesPerFrame, profile.FrameCycles));
        Assert.Equal(234, profile.VisibleHeight);
        Assert.NotSame(C64RegionProfile.Ntsc, profile);
    }

    [Fact]
    public void Revision_ShouldBeIgnoredInPalAndDefaultInNtsc()
    {
        Assert.Same(C64RegionProfile.Pal, C64RegionProfile.For(TvStandard.Pal, C64VicRevision.Ntsc6567R56A)); // układ NTSC nie dotyczy PAL
        Assert.Same(C64RegionProfile.Ntsc, C64RegionProfile.For(TvStandard.Ntsc));
        Assert.Same(C64RegionProfile.Pal, C64RegionProfile.Resolve(985_248, null, 985_248, "c64", C64VicRevision.Ntsc6567R56A));
        Assert.Same(C64RegionProfile.NtscR56A, C64RegionProfile.Resolve(1_022_727, null, 985_248, "c64", C64VicRevision.Ntsc6567R56A));
    }

    [Fact]
    public void R56A_ShouldMatchGeometryAndKeepFrameTiming()
    {
        var built = BuildR56A();
        var machine = built.Machine;
        var profile = C64RegionProfile.NtscR56A;
        var display = Assert.IsAssignableFrom<IC64MachineDisplay>(machine.Bus);

        Assert.Equal(1_022_727, machine.Timing.CpuClockHz);
        Assert.Equal(C64Geometry.RasterSize(TvStandard.Ntsc, C64VicRevision.Ntsc6567R56A), display.RasterSize);
        Assert.Equal((384, 234), display.RasterSize);

        var maxLine = 0;
        for (var step = 0; step < 3 * profile.FrameCycles / 61; step++)
        {
            machine.Run(61, CancellationToken.None);
            maxLine = Math.Max(maxLine, machine.Bus.Read(0xD012) | ((machine.Bus.Read(0xD011) & 0x80) << 1));
        }
        Assert.Equal(profile.LinesPerFrame - 1, maxLine);

        var frames = (IMachineDisplay)machine.Bus;
        machine.Run(2 * profile.FrameCycles, CancellationToken.None);
        var before = frames.FrameVersion;
        machine.Run(20 * profile.FrameCycles, CancellationToken.None);
        Assert.InRange(frames.FrameVersion - before, 19, 21);
    }

    [Fact]
    public void R56A_LightPenShouldAcceptExactlyTheVisibleLines()
    {
        static IC64LightPenInput NewPen() => Assert.IsAssignableFrom<IC64LightPenInput>(BuildR56A().Machine.Bus);

        Assert.True(NewPen().TriggerLightPenAtVisiblePixel(0, 233));
        Assert.False(NewPen().TriggerLightPenAtVisiblePixel(0, 234));
    }

    [Fact]
    public void LegacyMachine_ShouldRejectTheR56ARevision() =>
        Assert.Throws<ArgumentException>(() => C64Machine.Create(C64Machine.CreateTestRoms(), TvStandard.Ntsc, vicRevision: C64VicRevision.Ntsc6567R56A));
}
