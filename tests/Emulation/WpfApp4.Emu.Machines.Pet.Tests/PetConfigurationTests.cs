using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pet.Tests;

public sealed class PetConfigurationTests
{
    [Theory]
    [InlineData("pet-2001-8k", "pet-2001", 8, 0x2000)]
    [InlineData("pet-2001-16k", "pet-2001", 16, 0x4000)]
    [InlineData("pet-2001-32k", "pet-2001", 32, 0x8000)]
    [InlineData("pet-4000-16k", "pet-4000", 16, 0x4000)]
    [InlineData("pet-4000-32k", "pet-4000", 32, 0x8000)]
    [InlineData("pet-8000-32k", "pet-8000", 32, 0x8000)]
    [InlineData("pet-8000-96k", "pet-8000", 96, 0x8000)]
    public void Preset_ValidatesAndMapsConventionalRam(string id, string board, int ramKb, int end)
    {
        var model = PetModel.For(id)!;
        var configuration = PetConfigurations.Configuration(model);
        var validator = new ConfigurationValidator(PetConfigurations.Catalog);
        Assert.Equal(board, configuration.BoardKey);
        Assert.Equal(ramKb, configuration.NumberParameter(MachineConfiguration.RamParameter));
        Assert.True(validator.Validate(configuration).IsValid);
        Assert.False(validator.Validate(configuration.WithNumberParameter(MachineConfiguration.RamParameter, 7)).IsValid);
        var roms = new PetRomSet(new byte[model.BasicSize], new byte[PetRomSet.EditorSize],
            new byte[PetRomSet.KernalSize], new byte[PetRomSet.CharactersSize]);
        var bus = new PetBus(model, roms, new PetKeyboard(roms.Editor.Span, model.BusinessKeyboard));
        bus.Write((uint)(end - 1), 0x5a);
        Assert.Equal((byte)0x5a, bus.Read((uint)(end - 1)));
        if (end < 0x8000)
        {
            bus.Write((uint)end, 0x33);
            Assert.Equal((byte)0xff, bus.Read((uint)end));
        }
    }

    [Fact]
    public void OldProfileIds_AreNotAliases()
    {
        foreach (string id in new[] { "pet-2001-8", "pet-2001-32", "pet-4032", "pet-8032", "pet-8096" })
            Assert.Null(PetModel.For(id));
    }

    [Theory]
    [InlineData("superpet-6809", "6809")]
    [InlineData("superpet-6502", "6502")]
    public void SuperPetProfiles_SelectTheStartupCpuAndRequireWaterloo(string id, string cpu)
    {
        var config = PetConfigurations.ForProfile(id);
        Assert.Equal("superpet-sp9000", config.BoardKey);
        Assert.Equal(cpu, config.Parameter("startupCpu"));
        Assert.True(new ConfigurationValidator(PetConfigurations.Catalog).Validate(config).IsValid);
        Assert.Contains(PetConfigurations.RomSet(config).Files, file => file.Role == "waterloo");
        Assert.Contains(PetConfigurations.RomSet(config).Files, file => file.Role == "characters"
            && file.Paths[0].StartsWith("superpet/", StringComparison.Ordinal));
    }

    [Fact]
    public void Expanded8000_BanksBothWindows_AndProtectsWrites()
    {
        var model = PetModel.Pet8096;
        var roms = new PetRomSet(new byte[model.BasicSize], new byte[PetRomSet.EditorSize],
            new byte[PetRomSet.KernalSize], new byte[PetRomSet.CharactersSize]);
        var bus = new PetBus(model, roms, new PetKeyboard(roms.Editor.Span, model.BusinessKeyboard));
        bus.Write(PetBus.ExpansionRegisterAddress, 0x80);
        bus.Write(0x9000, 0x11);
        bus.Write(0xC123, 0x22);
        bus.Write(PetBus.ExpansionRegisterAddress, 0x8c);
        bus.Write(0x9000, 0x33);
        bus.Write(0xC123, 0x44);
        bus.Write(PetBus.ExpansionRegisterAddress, 0x8f);
        bus.Write(0x9000, 0x55);
        bus.Write(0xC123, 0x66);
        Assert.Equal((byte)0x33, bus.Read(0x9000));
        Assert.Equal((byte)0x44, bus.Read(0xC123));
        bus.Write(PetBus.ExpansionRegisterAddress, 0x80);
        Assert.Equal((byte)0x11, bus.Read(0x9000));
        Assert.Equal((byte)0x22, bus.Read(0xC123));
        bus.Write(PetBus.ExpansionRegisterAddress, 0);
        Assert.Equal((byte)0, bus.ExpansionRegister);
    }
}
