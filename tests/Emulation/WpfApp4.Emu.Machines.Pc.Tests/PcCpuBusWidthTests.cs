using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcCpuBusWidthTests
{
    [Theory]
    [InlineData("ibm-pc-5160", true)]
    [InlineData("ibm-ps2-25", false)]
    [InlineData("ibm-ps2-30", false)]
    [InlineData("generic-pc-8086", false)]
    public void Preset_ConstructsTheMappedCpuBusWidth(string id, bool is8088)
    {
        var config = PcPresets.All.Single(p => p.Id == id);
        var mapping = PcHardwareMapper.Map(PcModuleConfigurations.Catalog, config);
        Assert.Equal(is8088, mapping.Xt!.Is8088);
        var profile = new MachineProfile(id, "8086", mapping.ClockHz, [], [], []);
        var machine = PcMachine.Create(profile, new byte[8192], mapping.Xt with { XtIde = false }).Machine;
        Assert.Equal(is8088, Assert.IsType<Cpu8086>(machine.Cpu).Is8088);
    }
}
