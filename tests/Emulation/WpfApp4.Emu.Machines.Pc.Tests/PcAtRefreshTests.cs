namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcAtRefreshTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 8)]
    public void Refresh_FollowsPitChannelOneWithoutDma(bool stalls, int expectedStall)
    {
        var bus = new AtBus(refreshStalls: stalls);
        var initial = bus.In(0x61) & 0x10;
        bus.Advance(720);
        Assert.Equal(initial, bus.In(0x61) & 0x10);
        Assert.Equal(0, bus.TakeStallCycles(0));

        bus.Out(0x43, 0x54); // channel 1, rate generator, low byte
        bus.Out(0x41, 18);
        _ = bus.TakeStallCycles(0); // discard the initial output transition
        var before = bus.In(0x61) & 0x10;
        bus.Advance(100); // first complete rate-generator pulse
        Assert.NotEqual(before, bus.In(0x61) & 0x10);
        Assert.Equal(expectedStall, bus.TakeStallCycles(0));
        Assert.Equal(0, bus.TakeStallCycles(0));
        bus.Advance(91);
        Assert.Equal(before, bus.In(0x61) & 0x10);
        Assert.Equal(expectedStall, bus.TakeStallCycles(0));
    }

    [Fact]
    public void Refresh_RequestsCoalesceWhileBusIsPending()
    {
        var bus = new AtBus(refreshStalls: true);
        bus.Out(0x43, 0x54);
        bus.Out(0x41, 18);
        bus.Advance(1000);
        Assert.Equal(8, bus.TakeStallCycles(0));
        Assert.Equal(0, bus.TakeStallCycles(0));
    }

    [Fact]
    public void Refresh_PendingRequestSurvivesSnapshot()
    {
        var bus = new AtBus(bios: new byte[65536], refreshStalls: true);
        bus.Out(0x43, 0x54);
        bus.Out(0x41, 18);
        bus.Advance(100);
        var state = bus.CaptureState();
        var bit = bus.In(0x61) & 0x10;
        Assert.Equal(8, bus.TakeStallCycles(0));
        bus.Advance(100);
        bus.RestoreState(state);
        Assert.Equal(bit, bus.In(0x61) & 0x10);
        Assert.Equal(8, bus.TakeStallCycles(0));
    }
}
