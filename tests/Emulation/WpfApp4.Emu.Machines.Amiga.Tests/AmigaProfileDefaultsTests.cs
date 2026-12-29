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
    public void AllProfilesHaveExpectedBuiltInFloppyDriveCount()
    {
        Assert.All(AmigaProfile.All, profile =>
        {
            int expected = profile.Id is "a2000a-pal-1m" or "a2000-pal-1m" or "a2000-pal-1m-expanded" or "a2500-20-pal" or "a2500-30-pal" or "a3000-16-pal-2m" or "a3000-25-pal-2m-4m" or "a3000-pal-2m-16m" or "a3000-pal-2m-16m-p4" ? 2 : 1;
            Assert.Equal(expected, profile.BuiltInFloppyDrives);
        });
    }

    [Fact]
    public void BigBoxAndDesktopProfilesExposeAccuratePortsAndExpansionSlots()
    {
        AmigaProfile a1000 = AmigaProfile.All.Single(p => p.Id == "a1000-pal-512k");
        Assert.Contains(a1000.GetRearPanelPorts(), p => p.Id == "power" && p.DetailKey == "Amiga_Port_Detail_PowerIec");
        Assert.Contains(a1000.GetRearPanelPorts(), p => p.Id == "rf_tv" && p.DetailKey == "Amiga_Port_Detail_RfAdapter");
        Assert.Contains(a1000.GetRearPanelPorts(), p => p.Id == "keyboard" && p.DetailKey == "Amiga_Port_Detail_Rj11Keyboard");
        Assert.Contains(a1000.GetExpansionSlots(), s => s.Id == "side_expansion" && s.Count == 1);

        AmigaProfile a500 = AmigaProfile.All.Single(p => p.Id == "a500-pal-512k");
        Assert.Contains(a500.GetRearPanelPorts(), p => p.Id == "power" && p.DetailKey == "Amiga_Port_Detail_PowerDin5");
        Assert.Contains(a500.GetExpansionSlots(), s => s.Id == "side_expansion" && s.Count == 1);
        Assert.Contains(a500.GetExpansionSlots(), s => s.Id == "trapdoor" && s.Count == 1);

        AmigaProfile a1200 = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        Assert.Contains(a1200.GetRearPanelPorts(), p => p.Id == "rf_tv" && p.DetailKey == "Amiga_Port_Detail_RfRca");
        Assert.Contains(a1200.GetExpansionSlots(), s => s.Id == "trapdoor_a1200" && s.Count == 1);
        Assert.Contains(a1200.GetExpansionSlots(), s => s.Id == "clockport" && s.Count == 1);

        AmigaProfile a2000 = AmigaProfile.All.Single(p => p.Id == "a2000-pal-1m");
        Assert.Contains(a2000.GetRearPanelPorts(), p => p.Id == "keyboard" && p.DetailKey == "Amiga_Port_Detail_Din5Keyboard");
        Assert.Contains(a2000.GetRearPanelPorts(), p => p.Id == "scsi");
        Assert.Contains(a2000.GetExpansionSlots(), s => s.Id == "zorro2" && s.Count == 5);
        Assert.Contains(a2000.GetExpansionSlots(), s => s.Id == "video" && s.Count == 1);
        Assert.Contains(a2000.GetExpansionSlots(), s => s.Id == "cpu" && s.Count == 1);
        Assert.Contains(a2000.GetExpansionSlots(), s => s.Id == "isa16" && s.Count == 2);
        Assert.Contains(a2000.GetExpansionSlots(), s => s.Id == "isa8" && s.Count == 2);

        AmigaProfile a3000 = AmigaProfile.All.Single(p => p.Id == "a3000-25-pal-2m-4m");
        Assert.Contains(a3000.GetRearPanelPorts(), p => p.Id == "vga" && p.DetailKey == "Amiga_Port_Detail_Db15Vga");
        Assert.DoesNotContain(a3000.GetRearPanelPorts(), p => p.Id == "composite");
        Assert.Contains(a3000.GetRearPanelPorts(), p => p.Id == "scsi_internal" && p.DetailKey == "Amiga_Port_Detail_Scsi50");
        Assert.Contains(a3000.GetExpansionSlots(), s => s.Id == "zorro3" && s.Count == 4);
        Assert.Contains(a3000.GetExpansionSlots(), s => s.Id == "video" && s.Count == 1);
        Assert.Contains(a3000.GetExpansionSlots(), s => s.Id == "cpu" && s.Count == 1);
        Assert.Contains(a3000.GetExpansionSlots(), s => s.Id == "isa16" && s.Count == 2);
    }
}
