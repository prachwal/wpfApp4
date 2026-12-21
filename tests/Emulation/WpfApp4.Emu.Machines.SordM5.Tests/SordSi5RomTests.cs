using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordSi5RomTests
{
    [Fact]
    public void ExternalMemoryJumperMapsFourKiBWindowAlongsideCartridge()
    {
        var rom = new byte[SordM5Bus.RomSize];
        rom[0] = 0x56;
        rom[0x0fff] = 0x78;
        var cartridge = new byte[0x4000];
        cartridge[0] = 0x12;
        var bus = new SordM5Bus();
        bus.InsertCartridge(cartridge);
        bus.SetSi5Attached(true, rom, externalMemorySelect: true);
        Assert.Equal(0x12, bus.Read(0x2000));
        Assert.Equal(0x56, bus.Read(0x6000));
        Assert.Equal(0x78, bus.Read(0x6fff));
        Assert.Equal(0, bus.Read(0x7000));
        var snapshot = bus.CaptureState();
        bus.SetSi5Attached(false);
        bus.RestoreState(snapshot);
        Assert.True(bus.Si5ExternalMemorySelect);
        Assert.Equal(0x56, bus.Read(0x6000));
        Assert.Throws<InvalidOperationException>(() => bus.SetSi5Attached(true, rom));
        Assert.Throws<InvalidOperationException>(() => bus.InsertCartridge(new byte[0x5000]));
    }

    [Fact]
    public void RomSelectMapsEightKiBAndSurvivesRestore()
    {
        var rom = new byte[SordM5Bus.RomSize];
        rom[0] = 0x12;
        rom[^1] = 0x34;
        var bus = new SordM5Bus();
        bus.SetSi5Attached(true, rom);
        rom[0] = 0xff;
        Assert.Equal(0x12, bus.Read(0x2000));
        Assert.Equal(0x34, bus.Read(0x3fff));
        Assert.Equal(0xff, bus.Read(0x4000));
        bus.Write(0x2000, 0x55);
        Assert.Equal(0x12, bus.Read(0x2000));
        var snapshot = bus.CaptureState();
        bus.SetSi5Attached(false);
        Assert.Equal(0xff, bus.Read(0x2000));
        bus.RestoreState(snapshot);
        Assert.Equal(0x12, bus.Read(0x2000));
        Assert.Throws<InvalidOperationException>(() => bus.InsertCartridge(new byte[8192]));
    }

    [Fact]
    public void RomRejectsInvalidSizeAndCartridgeConflict()
    {
        var bus = new SordM5Bus();
        Assert.Throws<ArgumentException>(() => bus.SetSi5Attached(true, new byte[4096]));
        bus.InsertCartridge(new byte[8192]);
        Assert.Throws<InvalidOperationException>(() => bus.SetSi5Attached(true, new byte[8192]));
        Assert.Null(bus.Si5);
        bus.EjectCartridge();
        bus.SetSi5Attached(true);
        bus.InsertCartridge(new byte[8192]);
        Assert.True(bus.HasCartridge);
    }
}
