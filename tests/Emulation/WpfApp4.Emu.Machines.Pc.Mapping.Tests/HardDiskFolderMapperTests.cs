using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Mapping.Tests;

/// <summary>T17.13: an hdd-folder attachment is mapped (the module shares the folder after consent); what cannot be placed stays a gap.</summary>
public sealed class HardDiskFolderMapperTests
{
    private static MachineConfiguration Preset(string id) => PcPresets.All.Single(p => p.Id == id);

    private static MachineConfiguration WithFolder(MachineConfiguration source, string card, string point, string? path)
    {
        Dictionary<string, string>? settings = path is null ? null : new() { ["path"] = path };
        return source with
        {
            Components = [.. source.Components.Select(c => c.ComponentId == card
                ? c with { Attachments = new Dictionary<string, PlacedAttachment>(c.Attachments ?? new Dictionary<string, PlacedAttachment>()) { [point] = new(AttachmentIds.HardDiskFolder, settings) } }
                : c)],
        };
    }

    [Fact]
    public void AtDriveD_IsNoGap_AndTheRequestCarriesThePath()
    {
        var config = WithFolder(Preset("ibm-pc-5170"), CardIds.FdcHdcAt, "hd1", "shared/files");

        Assert.DoesNotContain(PcMappingGaps.HardDiskFolder, PcHardwareMapper.Gaps(config, PcBoards.Ibm5170));
        var request = Assert.Single(PcHardwareMapper.HardDiskFolders(config));
        Assert.Equal("hd1", request.Point);
        Assert.Equal("shared/files", request.Path);
    }

    [Fact]
    public void XtIdeDriveC_IsNoGap_ButDriveD_Is()
    {
        var xt = Preset("ibm-pc-5160") with { Components = [.. Preset("ibm-pc-5160").Components, new PlacedComponent(CardIds.Hdc)] };

        Assert.DoesNotContain(PcMappingGaps.HardDiskFolder, PcHardwareMapper.Gaps(WithFolder(xt, CardIds.Hdc, "hd0", "shared"), PcBoards.Ibm5160));
        Assert.Contains(PcMappingGaps.HardDiskFolder, PcHardwareMapper.Gaps(WithFolder(xt, CardIds.Hdc, "hd1", "shared"), PcBoards.Ibm5160));
    }

    [Fact]
    public void AFolderWithoutAPath_IsAGap()
    {
        var config = WithFolder(Preset("ibm-pc-5170"), CardIds.FdcHdcAt, "hd1", null);

        Assert.Contains(PcMappingGaps.HardDiskFolder, PcHardwareMapper.Gaps(config, PcBoards.Ibm5170));
    }
}
