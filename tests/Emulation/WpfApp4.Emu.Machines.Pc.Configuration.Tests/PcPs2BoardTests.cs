using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Configuration.Tests;

/// <summary>
/// T15.06: IBM PS/2 boards and the planar rules of the validator (the counterpart of wpf-app Ps2FamilyTests and Ps2Model30Tests, catalogue and validator part).
/// Slot counts, buses and RAM steps follow the Technical References of the models (Model 25/30: ISA 8-bit, 30-286: ISA 16-bit, 50/60: Micro Channel).
/// </summary>
public sealed class PcPs2BoardTests
{
    private static readonly ConfigurationValidator Validator = new(PcCatalogs.Ps2);

    private static MachineConfiguration Preset(string id) => PcPresets.All.Single(item => item.Id == id);

    private static MachineConfiguration With(string preset, params PlacedComponent[] extra) =>
        Preset(preset) with { Id = "test", Components = [.. Preset(preset).Components, .. extra] };

    private static string[] Errors(MachineConfiguration configuration) =>
        [.. Validator.Validate(configuration).Issues.Where(issue => issue.Severity == ConfigurationIssueSeverity.Error).Select(issue => issue.Code)];

    [Fact]
    public void Boards_DescribeSlotsBusesRamClocksAndPlanarDevices()
    {
        Assert.Equal(["ibm-ps2-25", "ibm-ps2-30", "ibm-ps2-30-286", "ibm-ps2-50", "ibm-ps2-60"], PcBoards.Ps2Boards);

        Assert.All(new[] { PcBoards.Ps2Model25, PcBoards.Ps2Model30 }, board => Assert.All(board.Slots, slot => Assert.Equal(SlotBus.Isa8, slot.Bus)));
        Assert.Equal(2, PcBoards.Ps2Model25.Slots.Count);
        Assert.Equal(3, PcBoards.Ps2Model30.Slots.Count);
        Assert.Equal([512, 640], PcBoards.Ps2Model25.RamKb);
        Assert.Equal(640, PcBoards.Ps2Model30.DefaultRamKb);
        Assert.Equal([8_000_000L], PcBoards.Ps2Model30.ClocksHz);
        Assert.Equal(["mcga", "planar-fdc", "planar-hdc", "planar-serial", "planar-parallel"], PcBoards.Ps2Model30.PlanarList);

        Assert.Equal(3, PcBoards.Ps2Model30286.Slots.Count);
        Assert.All(PcBoards.Ps2Model30286.Slots, slot => Assert.Equal(SlotBus.Isa16, slot.Bus));
        Assert.Equal(["planar-vga", "planar-fdc-144", "planar-hdc-at", "planar-serial", "planar-parallel"], PcBoards.Ps2Model30286.PlanarList);

        Assert.Equal(4, PcBoards.Ps2Model50.Slots.Count);
        Assert.Equal(8, PcBoards.Ps2Model60.Slots.Count);
        Assert.All(new[] { PcBoards.Ps2Model50, PcBoards.Ps2Model60 }, board =>
        {
            Assert.All(board.Slots, slot => Assert.Equal(SlotBus.Mca, slot.Bus));
            Assert.Equal(1024, board.DefaultRamKb);
            Assert.Equal([10_000_000L], board.ClocksHz);
        });
        Assert.Equal(7168, PcBoards.Ps2Model50.RamKb.Max());
        Assert.Equal(15360, PcBoards.Ps2Model60.RamKb.Max());
    }

    [Fact]
    public void PlanarElements_AreRequired()
    {
        MachineConfiguration only = Preset("ibm-ps2-30") with { Components = [new PlacedComponent(CardIds.Mcga)] };

        Assert.Contains("planar-required", Errors(only));
    }

    [Theory]
    [InlineData("ibm-ps2-30", "cga")]
    [InlineData("ibm-ps2-30", "ega")]
    [InlineData("ibm-ps2-30", "fdc")]
    [InlineData("ibm-ps2-30", "hdc")]
    [InlineData("ibm-ps2-30", "multiio")]
    [InlineData("ibm-ps2-30", "serial")]
    [InlineData("ibm-ps2-30", "parallel")]
    [InlineData("ibm-ps2-30-286", "fdc-at")]
    public void CardsDuplicatingPlanarFunctions_AreRefused(string preset, string card)
    {
        Assert.Contains("board-mismatch", Errors(With(preset, new PlacedComponent(card, "slot1"))));
    }

    [Fact]
    public void PlanarFloppy_AcceptsOnly35Inch720OnTheXtBoards()
    {
        MachineConfiguration with360 = Preset("ibm-ps2-30") with
        {
            Components = [.. Preset("ibm-ps2-30").Components.Select(item => item.ComponentId == CardIds.PlanarFdc
                ? item with { Attachments = new Dictionary<string, PlacedAttachment> { ["driveA"] = new(AttachmentIds.Floppy525360) } }
                : item)],
        };

        Assert.Equal(["attachment-card"], Errors(with360));
        Assert.Empty(Errors(Preset("ibm-ps2-30")));
    }

    [Fact]
    public void SoundCards_FitTheIsaSlots_OfTheModel30And30286()
    {
        Assert.Empty(Errors(With("ibm-ps2-30", new PlacedComponent("adlib", "slot1"),
            new PlacedComponent("sb", "slot2", new Dictionary<string, string> { ["irq"] = "5" }))));
        Assert.Empty(Errors(With("ibm-ps2-30-286", new PlacedComponent("adlib", "slot1"))));
    }

    [Fact]
    public void SoundBlasterOnIrq7_ConflictsWithThePlanarParallelPort()
    {
        Assert.Contains("irq-conflict", Errors(With("ibm-ps2-30", new PlacedComponent("sb", "slot2"))));
    }

    [Fact]
    public void McaBoards_OfferNoIsaCards_OnlyThePlanarParts()
    {
        foreach (string board in new[] { "ibm-ps2-50", "ibm-ps2-60" })
        {
            string[] offered = [.. PcCatalogs.Ps2.CompatibleWith(board).Select(card => card.Id)];

            Assert.DoesNotContain("adlib", offered);
            Assert.DoesNotContain("sb", offered);
            Assert.DoesNotContain("vga", offered);
            Assert.Contains("planar-vga", offered);
            Assert.Contains("planar-fdc-144", offered);
            Assert.Contains("planar-hdc-at", offered);
        }
    }
}
