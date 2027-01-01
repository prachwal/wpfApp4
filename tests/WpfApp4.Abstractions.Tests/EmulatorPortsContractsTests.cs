using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class EmulatorPortsContractsTests
{
    [Fact]
    public void Catalog_ShouldCoverAll45MachinesWithNonEmptyGroups()
    {
        Assert.Equal(45, MachinePortGroupCatalog.All.Count);
        foreach (var (machineId, groups) in MachinePortGroupCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(machineId));
            Assert.NotEmpty(groups);
            Assert.Equal(groups.Count, groups.Distinct().Count());
        }
    }

    [Fact]
    public void Catalog_ShouldGroupKeyFamiliesConsistently()
    {
        Assert.Contains(MachinePortGroup.CommodoreBus, MachinePortGroupCatalog.GetGroups("c64"));
        Assert.Contains(MachinePortGroup.CommodoreBus, MachinePortGroupCatalog.GetGroups("pet"));
        Assert.Contains(MachinePortGroup.ExpansionStorage, MachinePortGroupCatalog.GetGroups("pc"));
        Assert.Contains(MachinePortGroup.ExpansionStorage, MachinePortGroupCatalog.GetGroups("amiga"));
        Assert.Contains(MachinePortGroup.TerminalAscii, MachinePortGroupCatalog.GetGroups("cpm"));
        Assert.Contains(MachinePortGroup.GameControllers, MachinePortGroupCatalog.GetGroups("nes"));
        Assert.Empty(MachinePortGroupCatalog.GetGroups("unknown-machine"));
    }
}
