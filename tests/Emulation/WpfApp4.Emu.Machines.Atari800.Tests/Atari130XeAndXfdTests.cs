using Xunit;

namespace WpfApp4.Emu.Machines.Atari800.Tests;

public sealed class Atari130XeAndXfdTests
{
    [Fact]
    public void OpenXfdImage_92160Bytes_ParsesCorrectly()
    {
        var tempFile = Path.GetTempFileName() + ".xfd";
        try
        {
            var data = new byte[92160];
            File.WriteAllBytes(tempFile, data);
            var img = AtariAtrDiskImage.Open(tempFile, writable: true);
            Assert.Equal(128, img.SectorSize);
            Assert.Equal(720, img.SectorCount);
            
            var sector1 = img.ReadSector(1);
            Assert.Equal(128, sector1.Length);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void Atari130XePal_BankingViaPortB()
    {
        var osRom = new byte[16384];
        var basicRom = new byte[8192];
        var profile = Atari800Profile.Atari130XePal;
        Assert.True(profile.IsXl);
        Assert.True(profile.IsPal);
        Assert.Equal(128, profile.RamKb);

        var machine = Atari800Machine.Create(profile, osRom, basicRom);
        var bus = machine.Devices["bus"] as Atari800Bus;
        Assert.NotNull(bus);
        Assert.Equal(128, bus.RamKb);

        bus.Write(0xD303, 0xFF);
        bus.Write(0xD301, 0xEF);

        bus.Write(0x4000, 0xAB);
        Assert.Equal(0xAB, bus.Peek(0x4000));
    }
}
