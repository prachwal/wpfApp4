using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaProfileDefaultsTests
{
    [Fact]
    public void HddProfilesHaveExpectedDefaultsAndRearPanelPorts()
    {
        AmigaProfile a600Hdd = AmigaProfile.All.Single(p => p.Id == "a600-pal-2m-hdd");
        Assert.Equal(1, a600Hdd.BuiltInFloppyDrives);
        Assert.True(a600Hdd.HasIde);
        Assert.False(a600Hdd.HasPcmcia);
        Assert.Equal("images/amiga/hdd/workbench-40mb.hdf", a600Hdd.DefaultHdfPath);

        IReadOnlyList<AmigaPortInfo> a600Ports = a600Hdd.GetRearPanelPorts();
        Assert.Contains(a600Ports, p => p.Id == "composite" && p.IsAvailable && p.DetailKey == "Amiga_Port_Detail_RcaColor");
        Assert.Contains(a600Ports, p => p.Id == "ide" && p.IsAvailable);
        Assert.DoesNotContain(a600Ports, p => p.Id == "pcmcia");

        AmigaProfile a1200Hdd = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m-hdd");
        Assert.Equal(1, a1200Hdd.BuiltInFloppyDrives);
        Assert.True(a1200Hdd.HasIde);
        Assert.True(a1200Hdd.HasPcmcia);
        Assert.Equal("images/amiga/hdd/workbench-40mb.hdf", a1200Hdd.DefaultHdfPath);

        IReadOnlyList<AmigaPortInfo> a1200Ports = a1200Hdd.GetRearPanelPorts();
        Assert.Contains(a1200Ports, p => p.Id == "composite" && p.IsAvailable && p.DetailKey == "Amiga_Port_Detail_RcaColor");
        Assert.Contains(a1200Ports, p => p.Id == "ide" && p.IsAvailable);
        Assert.Contains(a1200Ports, p => p.Id == "pcmcia" && p.IsAvailable);
    }

    [Fact]
    public void AllProfilesDefaultToOneBuiltInFloppyDrive()
    {
        Assert.All(AmigaProfile.All, profile => Assert.Equal(1, profile.BuiltInFloppyDrives));
    }
}
