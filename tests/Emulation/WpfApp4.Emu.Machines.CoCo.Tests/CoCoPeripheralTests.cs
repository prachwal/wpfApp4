namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoPeripheralTests
{
    [Theory]
    [InlineData(CoCoBus.CoCoProfile, 0xFF49)]
    [InlineData(CoCoBus.Dragon32Profile, 0xFF41)]
    public void DiskControllerMapsRomAndTrackRegister(string profile, ushort trackRegister)
    {
        CoCoBus bus = new(profile);
        byte[] rom = new byte[8192];
        rom[0] = 0x42;
        bus.AttachDiskController(rom);
        Assert.Equal(0x42, bus.Read(0xC000));
        bus.Write(trackRegister, 7);
        Assert.Equal(7, bus.Read(trackRegister));
        bus.DetachDiskController();
        Assert.Equal(0xFF, bus.Read(0xC000));
    }

    [Fact]
    public void DragonPrinterCapturesRisingStrobe()
    {
        CoCoBus bus = new(CoCoBus.Dragon32Profile);
        List<byte> bytes = [];
        bus.PrinterByte = bytes.Add;
        bus.Write(0xFF02, 0xFF);
        bus.Write(0xFF03, 0x04);
        bus.Write(0xFF02, 0x41);
        bus.Write(0xFF20, 0x02);
        bus.Write(0xFF21, 0x04);
        bus.Write(0xFF20, 0x02);
        Assert.Equal(0x41, Assert.Single(bytes));
    }
}
