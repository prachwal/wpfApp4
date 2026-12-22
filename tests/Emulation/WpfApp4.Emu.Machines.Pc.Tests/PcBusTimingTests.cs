using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcBusTimingTests
{
    private static BuiltMachine Build(string model = "slots", bool exact = true, bool mda = false, long clock = PcMachine.ClockHz, bool ega = false, bool mcga = false)
    {
        var bios = new byte[65536];
        bios[0xFFF0] = 0xF4;
        return PcMachine.Create(new MachineProfile("timing", "8086", clock, [], [], []), bios,
            new PcHardware(DriveB: false, ExactTiming: exact, MdaAdapter: mda, EgaAdapter: ega, McgaAdapter: mcga,
                Timing: new BoardTiming(true, new DramRefreshTiming(true, 4), new CgaWaitTiming(model, 5.8125))));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void OtherVideoAdapters_ShouldNotChargeCgaWait(bool ega, bool mcga)
    {
        var bus = (PcBus)Build(ega: ega, mcga: mcga).Machine.Bus;
        bus.Read(PcBus.VideoStart);
        bus.Write(PcBus.VideoStart, 0x42);
        Assert.Equal(0, bus.TakeStallCycles(0));
    }

    [Fact]
    public void Slots_ShouldWaitAtAllSixteenCgaPhases()
    {
        var bus = (PcBus)Build().Machine.Bus;
        // Indexed by hdot phase, rather than by elapsed CPU cycles.
        int[] expected = [6, 5, 5, 5, 4, 4, 4, 3, 8, 8, 8, 7, 7, 7, 6, 6];
        Assert.Equal(16, expected.Length);
        for (var phase = 0; phase < 16; phase++)
        {
            bus.Reset();
            bus.TakeStallCycles(phase * 11 % 16); // 3 * 11 = 1 mod 16
            bus.Read(PcBus.VideoStart);
            Assert.Equal(expected[phase], bus.TakeStallCycles(0));
        }
    }

    [Fact]
    public void Average_ShouldAccumulateFractionAndChargeReadsAndWritesOnlyForCga()
    {
        var bus = (PcBus)Build("average").Machine.Bus;
        for (var i = 0; i < 8; i++)
        {
            bus.Read(PcBus.VideoStart);
            bus.Write(PcBus.VideoStart, 0x42);
        }
        bus.Read(0x100);
        Assert.Equal(93, bus.TakeStallCycles(0));
        Assert.Equal(0, bus.TakeStallCycles(0));
        var mono = (PcBus)Build(mda: true).Machine.Bus;
        mono.Read(PcBus.VideoStart);
        mono.Write(PcBus.VideoStart, 0);
        Assert.Equal(0, mono.TakeStallCycles(0));
        var fast = (PcBus)Build(exact: false).Machine.Bus;
        fast.Read(PcBus.VideoStart);
        Assert.Equal(0, fast.TakeStallCycles(0));
    }

    [Fact]
    public void Refresh_ShouldFollowPitAndDmaProgramming()
    {
        var bus = (PcBus)Build().Machine.Bus;
        bus.Out(0x43, 0x54); // channel 1, low byte, mode 2
        bus.Out(0x41, 18);
        bus.Advance(72);
        Assert.Equal(0, bus.TakeStallCycles(0)); // DMA masked
        bus.Out(0x0B, 0x10); // channel 0, auto-initialize
        bus.Out(0x0A, 0); // unmask channel 0
        bus.Advance(72);
        Assert.Equal(4, bus.TakeStallCycles(0));
        bus.Out(0x43, 0x54);
        bus.Out(0x41, 36);
        bus.Advance(144);
        Assert.Equal(4, bus.TakeStallCycles(0));
        bus.Out(0x0A, 4); // mask again
        bus.Advance(144);
        Assert.Equal(0, bus.TakeStallCycles(0));
    }

    [Fact]
    public void Timing_ShouldSurviveSnapshotAndReset()
    {
        var bus = (PcBus)Build().Machine.Bus;
        bus.TakeStallCycles(7);
        bus.Read(PcBus.VideoStart);
        var state = bus.CaptureState();
        var wait = bus.TakeStallCycles(0);
        bus.TakeStallCycles(9);
        bus.RestoreState(state);
        Assert.Equal(wait, bus.TakeStallCycles(0));
        bus.Reset();
        bus.Read(PcBus.VideoStart);
        Assert.Equal(6, bus.TakeStallCycles(0));
        Assert.Throws<InvalidDataException>(() => ((PcBus)Build("average").Machine.Bus).RestoreState(state));
    }

    [Fact]
    public void Slots_ShouldScaleForOtherCpuClocks()
    {
        var bus = (PcBus)Build(clock: 8_000_000).Machine.Bus;
        bus.Read(PcBus.VideoStart);
        Assert.Equal(9, bus.TakeStallCycles(0));
    }
}
