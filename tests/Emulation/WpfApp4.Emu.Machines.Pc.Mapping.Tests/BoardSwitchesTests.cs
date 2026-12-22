using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Mapping.Tests;

/// <summary>Ported from wpf-app BoardSwitchesTests/CpuParameterTests/PcMemoryLayoutTests; SW1 values follow PcSwitches.Sw1 of wpfApp4 (no coprocessor bit).</summary>
public sealed class BoardSwitchesTests
{
    private static readonly BoardSwitches Switches = new(PcCatalogs.Xt);
    private static readonly BoardSwitches AtSwitches = new(PcCatalogs.At);

    private static MachineConfiguration Preset(string id) => PcPresets.All.Single(p => p.Id == id);

    private static string Value(IReadOnlyList<SwitchSummaryItem> items, string label) => items.Single(item => item.Label == label).Value;

    [Theory]
    [InlineData("ibm-ps2-25")]
    [InlineData("ibm-ps2-30")]
    public void Ps2XtBoards_MapPlanarKeyboardAndDoNotUseXtDmaRefresh(string id)
    {
        var config = Preset(id);
        var board = PcBoards.All.Single(item => item.Key == id);
        var hardware = PcHardwareMapper.ToXt(config, board);
        Assert.True(hardware.Ps2Planar);
        Assert.False(hardware.Is8088);
        Assert.True(hardware.McgaAdapter);
        Assert.True(hardware.Floppy35720);
        Assert.False(board.TimingOrDefault.DramRefreshOrOff.Enabled);
        Assert.False(PcHardwareMapper.ToXt(Preset("ibm-pc-5150"), PcBoards.Ibm5150).Ps2Planar);
    }

    [Theory]
    [InlineData("generic-pc-8088", "2 (A:, B:)", "CGA 80x25", "0x6F")]
    [InlineData("generic-pc-8086", "2 (A:, B:)", "EGA / VGA (karta EGA)", "0x4F")]
    [InlineData("ibm-pc-5150", "2 (A:, B:)", "CGA 80x25", "0x6F")]
    [InlineData("generic-pc-8088-mda", "2 (A:, B:)", "MDA / Hercules", "0x7F")]
    public void XtPresets_DescribeSwitchesAsTheBiosReadsThem(string preset, string floppies, string monitor, string sw1)
    {
        var items = Switches.Describe(Preset(preset));

        Assert.Equal(floppies, Value(items, "Stacje dyskietek"));
        Assert.Equal(monitor, Value(items, "Typ monitora"));
        Assert.Equal(sw1, Value(items, "SW1"));
        Assert.Equal("tak", Value(items, "Koprocesor 8087"));
    }

    [Fact]
    public void XtSw1_MatchesPcSwitches()
    {
        var config = Preset("ibm-pc-5150");
        var board = PcBoards.Ibm5150;
        var hardware = PcHardwareMapper.ToXt(config, board);

        Assert.Equal($"0x{PcSwitches.Sw1(hardware, hardware.EgaAdapter):X2}", Value(Switches.Describe(config), "SW1"));
    }

    [Fact]
    public void AtPreset_DescribesDriveAndVideoFromTheCard()
    {
        var items = AtSwitches.Describe(Preset("ibm-pc-5170"));

        Assert.Equal("wg karty", Value(items, "Stacja A:"));
        Assert.Equal("brak", Value(items, "Stacja B:"));
        Assert.Equal("EGA (karta)", Value(items, "Wideo"));
        Assert.Equal("2 MB (640 KB + 1 MB rozszerzonej)", Value(items, "Pamięć RAM"));
    }

    [Fact]
    public void AtPreset_DescribesConfiguredRam()
    {
        var config = Preset("ibm-pc-5170").WithNumberParameter(MachineConfiguration.RamParameter, 4096);

        Assert.Equal("4 MB (640 KB + 3 MB rozszerzonej)", Value(AtSwitches.Describe(config), "Pamięć RAM"));
        Assert.Equal("512 KB", Value(AtSwitches.Describe(config.WithNumberParameter(MachineConfiguration.RamParameter, 512)), "Pamięć RAM"));
    }

    [Fact]
    public void Ps2And386Boards_ReturnEmptyUntilT15AndT16()
    {
        Assert.Empty(new BoardSwitches(PcCatalogs.Ps2).Describe(Preset("ibm-ps2-30")));
        Assert.Empty(new BoardSwitches(PcCatalogs.Pc386).Describe(Preset("generic-pc-386")));
        Assert.Empty(Switches.Describe(Preset("ibm-pc-5150") with { BoardKey = "nope" }));
    }

    [Fact]
    public void CoprocessorIsNamedByProcessor()
    {
        var xt8086 = Preset("ibm-pc-5150") with { Parameters = new Dictionary<string, string> { ["cpu"] = "8086" } };
        var at = Preset("ibm-pc-5170");

        Assert.Equal("tak", Value(Switches.Describe(xt8086), "Koprocesor 8087"));
        Assert.Equal("tak", Value(AtSwitches.Describe(at), "Koprocesor 80287"));
        Assert.Equal("nie", Value(AtSwitches.Describe(at with { Components = [.. at.Components.Where(c => c.ComponentId != CardIds.Coprocessor)] }), "Koprocesor 80287"));
    }

    [Fact]
    public void CpuParameter_XtBoardsOffer8088Default8086_AtOffers80286()
    {
        foreach (var board in new[] { PcBoards.Ibm5150, PcBoards.Ibm5160 })
        {
            var cpu = board.ParameterList.Single(p => p.Key == "cpu");
            Assert.Equal(ParameterKind.Model, cpu.Kind);
            Assert.Equal("8088", cpu.Default);
            Assert.Equal(["8088", "8086"], cpu.Options.Select(o => o.Value));
        }
        var at = PcBoards.Ibm5170.ParameterList.Single(p => p.Key == "cpu");
        Assert.Equal(["80286"], at.Options.Select(o => o.Value));
        Assert.Equal("80286", at.Default);
    }

    [Fact]
    public void Processor_UsesParameterOrBoardDefault()
    {
        MachineConfiguration Config(BoardSpec board, string? cpu) =>
            new("t", "t", board.Key, [], Parameters: cpu is null ? null : new Dictionary<string, string> { ["cpu"] = cpu });

        Assert.Equal("8088", PcHardwareMapper.Processor(Config(PcBoards.Ibm5150, null), PcBoards.Ibm5150));
        Assert.Equal("8086", PcHardwareMapper.Processor(Config(PcBoards.Ibm5150, "8086"), PcBoards.Ibm5150));
        Assert.Equal("80286", PcHardwareMapper.Processor(Config(PcBoards.Ibm5170, null), PcBoards.Ibm5170));
    }

    [Fact]
    public void Validator_ReportsUnknownParameterAndBadCpu()
    {
        string[] Codes(MachineConfiguration c) => [.. new ConfigurationValidator(PcCatalogs.Xt).Validate(c).Issues.Select(i => i.Code)];
        MachineConfiguration With(string key, string value) =>
            new("t", "t", "ibm-pc-5150", [], Parameters: new Dictionary<string, string> { [key] = value });

        Assert.Empty(Codes(With("cpu", "8086")));
        Assert.Equal(["parameter-value"], Codes(With("cpu", "80186")));
        Assert.Equal(["parameter-value"], Codes(With("ram", "8")));
        Assert.Equal(["parameter-unknown"], Codes(With("unknown", "8")));
    }

    [Theory]
    [InlineData("8088", "8087")]
    [InlineData("8086", "8087")]
    [InlineData("80286", "80287")]
    [InlineData("80386", "80387")]
    [InlineData("80486sx", "80487SX")]
    [InlineData("80486dx", "487 (wbudowany)")]
    [InlineData("80486dx2", "487 (wbudowany)")]
    public void CoprocessorNaming_FollowsProcessor(string cpu, string coprocessor) =>
        Assert.Equal(coprocessor, CoprocessorNaming.For(cpu));

    [Theory]
    [InlineData("8088", "Intel 8088")]
    [InlineData("80386", "Intel 80386")]
    [InlineData("80486sx", "Intel 80486SX")]
    [InlineData("80486dx", "Intel 80486DX")]
    [InlineData("80486dx2", "Intel 80486DX2")]
    public void ProcessorName_Formats486VariantsInUppercase(string cpu, string expected) =>
        Assert.Equal(expected, CoprocessorNaming.ProcessorName(cpu));

    [Theory]
    [InlineData(64, 64, 0, 0)]
    [InlineData(512, 512, 0, 0)]
    [InlineData(640, 640, 0, 0)]
    [InlineData(1024, 640, 0, 0)]
    [InlineData(2048, 640, 1024, 0)]
    [InlineData(3072, 640, 2048, 0)]
    [InlineData(16384, 640, 15360, 0)]
    [InlineData(32768, 640, 15360, 16384)]
    [InlineData(65536, 640, 15360, 49152)]
    public void MemoryLayout_SplitsConventionalExtendedAndAbove16MiB(int ramKb, int conventional, int extended, int above)
    {
        Assert.Equal(new PcMemoryLayout(conventional, extended, above), PcMemoryLayout.For(ramKb));
    }

    [Theory]
    [InlineData(512, "512 KB")]
    [InlineData(640, "640 KB")]
    [InlineData(1024, "1 MB (640 KB, bez rozszerzonej)")]
    [InlineData(2048, "2 MB (640 KB + 1 MB rozszerzonej)")]
    [InlineData(4096, "4 MB (640 KB + 3 MB rozszerzonej)")]
    [InlineData(16384, "16 MB (640 KB + 15 MB rozszerzonej)")]
    [InlineData(32768, "32 MB (640 KB + 15 MB rozszerzonej + 16 MB powyżej 16 MB)")]
    [InlineData(65536, "64 MB (640 KB + 15 MB rozszerzonej + 48 MB powyżej 16 MB)")]
    public void MemoryLabel_ShowsConventionalAndExtended(int ramKb, string label) =>
        Assert.Equal(label, PcMemoryLayout.Label(ramKb));
}
