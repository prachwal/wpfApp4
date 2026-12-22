using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcPs2PlanarTests
{
    private static PcBus Build(bool planar = true)
    {
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", 8_000_000, [], [], []);
        return (PcBus)PcMachine.Create(profile, new byte[65536],
            new PcHardware(Is8088: false, Ps2Planar: planar, McgaAdapter: planar, AtCompatibleFdc: planar, Floppy35720: planar)).Machine.Bus;
    }

    [Fact]
    public void Keyboard_ReadsSetOneWithoutXtLatch_AndRestoresPendingBytes()
    {
        var bus = Build();
        bus.SetKey(0x1E, true);
        bus.SetKey(0x1E, false);
        Assert.Equal(2, bus.In(0x20) & 2);
        Assert.Equal(0x1E, bus.In(0x60));
        var state = bus.CaptureState();
        bus.Out(0x61, 0xC0);
        Assert.Equal(0, bus.In(0x61));
        bus.Advance(10_000);
        Assert.Equal(0x9E, bus.In(0x60));
        bus.RestoreState(state);
        bus.Advance(10_000);
        Assert.Equal(0x9E, bus.In(0x60));
        Assert.Equal(0, bus.In(0x60));
        bus.Reset();
        bus.SetKey(0x30, true);
        Assert.Equal(0x30, bus.In(0x60));
    }

    [Fact]
    public void PlanarStatus_ReportsCoprocessorDiskAndTimerWithoutXtSwitches()
    {
        var bus = Build();
        Assert.Equal(4, bus.In(0x62) & 6);
        bus.Out(0x61, 3);
        Assert.Equal(3, bus.In(0x61) & 3);
        Assert.Equal(0xFF, bus.In(0x63));
    }
}
