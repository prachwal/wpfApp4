using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Kaypro.Tests;

public sealed class KayproConfigurationTests
{
    [Fact]
    public void KayproFourRequiresAndMapsFourKilobyteMonitor()
    {
        Assert.Throws<ArgumentException>(() => KayproMachine.Create(KayproProfile.Kaypro4Rom, bootRom: new byte[KayproMachine.RomSize]));
        byte[] rom = new byte[KayproMachine.Kaypro4RomSize];
        rom[0x0800] = 0x42;
        var machine = KayproMachine.Create(KayproProfile.Kaypro4Rom, bootRom: rom);
        Assert.Equal(0x42, machine.Machine.Bus.Read(0x0800));

        var fallback = KayproMachine.Create(KayproProfile.Kaypro4Rom);
        _ = fallback.Machine.Run(50_000, CancellationToken.None);
        Assert.Contains("KAYPRO II", ((KayproBus)fallback.Machine.Bus).Video.ReadScreenText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "kaypro-ii", "builtin")]
    [InlineData(1, "kaypro-ii", "149c")]
    [InlineData(2, "kaypro-4", "232")]
    public void BoardAndRomReachFactory(int index, string board, string rom)
    {
        var config = KayproConfigurations.For(KayproProfile.All[index]);
        Assert.True(new ConfigurationValidator(KayproConfigurations.Catalog).Validate(config).IsValid);
        Assert.Equal(board, config.BoardKey);
        Assert.Equal(rom, KayproConfigurations.RomSetFor(config).Id);
        var machine = KayproMachine.Create(config);
        Assert.Equal(KayproProfile.DefaultClockHz, machine.Machine.Timing.CpuClockHz);
    }

    [Fact]
    public void RejectsRomForOtherBoard()
    {
        var config = KayproConfigurations.For(KayproProfile.Kaypro2Rom) with
        {
            Parameters = new Dictionary<string, string> { ["romSet"] = "232" }
        };
        Assert.False(new ConfigurationValidator(KayproConfigurations.Catalog).Validate(config).IsValid);
    }
}
