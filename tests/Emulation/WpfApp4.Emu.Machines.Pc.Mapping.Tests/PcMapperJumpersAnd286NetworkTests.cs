using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;

namespace WpfApp4.Emu.Machines.Pc.Mapping.Tests;

public sealed class PcMapperJumpersAnd286NetworkTests
{
    [Fact]
    public void Mapper_MapsNonDefaultJumpersAnd286Ne2000_WithoutGaps()
    {
        var xtConfig = new MachineConfiguration(
            Id: "test-xt-jumpers",
            Name: "Test XT Jumpers",
            BoardKey: PcBoards.Ibm5150Key,
            Parameters: new Dictionary<string, string> { ["ram"] = "640", ["clock"] = "4772727" },
            Components:
            [
                new(CardIds.Cga, "slot1"),
                new(CardIds.Fdc, "slot2"),
                new(CardIds.SoundBlaster, "slot3", Settings: new Dictionary<string, string> { ["port"] = "0x240", ["irq"] = "2", ["dma"] = "3" }),
                new(CardIds.MultiIo, "slot4", Settings: new Dictionary<string, string> { ["com.port"] = "0x2F8", ["lpt.port"] = "0x278" }),
            ]);

        var xtMap = PcHardwareMapper.Map(PcModuleConfigurations.Catalog, xtConfig);
        Assert.DoesNotContain(PcMappingGaps.Jumpers, xtMap.Gaps);
        Assert.Equal(new SoundBlasterConfig(0x240, 2, 3), xtMap.Xt!.SoundBlasterJumpers);
        Assert.Equal(new PcPortConfig(0x2F8, 3), xtMap.Xt.Com1Jumpers);
        Assert.Equal(new PcPortConfig(0x278, 5), xtMap.Xt.Lpt1Jumpers);

        var atConfig = new MachineConfiguration(
            Id: "test-at-ne2000",
            Name: "Test AT NE2000",
            BoardKey: PcBoards.Ibm5170Key,
            Parameters: new Dictionary<string, string> { ["ram"] = "2048", ["clock"] = "6000000" },
            Components:
            [
                new(CardIds.Ega, "slot1"),
                new(CardIds.FdcHdcAt, "slot2"),
                new(CardIds.Ne2000, "slot3", Settings: new Dictionary<string, string> { ["port"] = "0x320", ["irq"] = "11" }),
            ]);

        var atMap = PcHardwareMapper.Map(PcModuleConfigurations.Catalog, atConfig);
        Assert.DoesNotContain(PcMappingGaps.Network, atMap.Gaps);
        Assert.DoesNotContain(PcMappingGaps.Jumpers, atMap.Gaps);
        Assert.Equal(new Ne2000Config(0x320, 11), atMap.At!.Network);
    }
}
