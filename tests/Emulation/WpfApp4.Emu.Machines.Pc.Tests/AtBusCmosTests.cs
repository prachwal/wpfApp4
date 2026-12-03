using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Rejestry CMOS widziane przez magistralę AT (wycięte z testów CMOS, bo dotyczą płyty AT).</summary>
public sealed class AtBusCmosTests
{
    [Fact]
    public void AtBus_ShouldExposeCmosAndNmiMask()
    {
        var bus = new AtBus();
        bus.Out(0x70, 0x8D);
        Assert.True(bus.NmiMasked);
        Assert.Equal(0x80, bus.In(0x71));
    }

    [Fact]
    public void AtProfile_ShouldReportTwo1200KbFloppyDrives()
    {
        var bus = new AtBus();
        bus.Out(0x70, 0x10);
        Assert.Equal(0x22, bus.In(0x71));
    }

    [Fact]
    public void AtProfile_ShouldReportType2HardDisk()
    {
        var bus = new AtBus();
        bus.Out(0x70, 0x12);
        Assert.Equal(0x20, bus.In(0x71));
        bus.Out(0x70, 0x19);
        Assert.Equal(0, bus.In(0x71));
    }
}
