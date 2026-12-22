using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Mapping.Tests;

/// <summary>Mapper applied to the built-in presets gives the records PcProfiles builds today (plus the documented extras), and reports the gaps.</summary>
public sealed class PcHardwareMapperTests
{
    private static MachineConfiguration Preset(string id) => PcPresets.All.Single(p => p.Id == id);

    private static ConfigurationCatalog CatalogOf(MachineConfiguration config) =>
        PcCatalogs.All.Single(c => c.Boards.Any(b => b.Key == config.BoardKey));

    private static PcMapping Map(MachineConfiguration config, bool image = false) => PcHardwareMapper.Map(CatalogOf(config), config, image);

    private static readonly string[] ExtraTiles = [CardIds.MultiIo, CardIds.Cassette, CardIds.ExactTiming, CardIds.Coprocessor, CardIds.VirtMouse];

    /// <summary>What PcProfiles models: the preset without COM/LPT/cassette/exact timing tiles, and the video card swapped.</summary>
    private static MachineConfiguration ProfileLike(string preset, string video, bool addDriveB1440 = false)
    {
        var source = Preset(preset);
        var components = source.Components.Where(c => !ExtraTiles.Contains(c.ComponentId))
            .Select(c => c.ComponentId is CardIds.Cga or CardIds.Ega ? c with { ComponentId = video } : c)
            .Select(c => addDriveB1440 && c.ComponentId == CardIds.FdcHdcAt
                ? c with { Attachments = new Dictionary<string, PlacedAttachment>(c.Attachments!) { ["driveB"] = new(AttachmentIds.Floppy35144) } }
                : c)
            .ToList();
        return source with { Components = components };
    }

    /// <summary>The records the old PcProfiles built (removed in T17 B2): XT board, drive B, 640 KB, video card by profile.</summary>
    private static PcHardware LegacyXt(string video, bool xtIde) => new(
        DriveB: true, RamKb: 640, ExactTiming: false, MdaAdapter: video == CardIds.Mda, HerculesAdapter: video == CardIds.Hercules,
        EgaAdapter: video is CardIds.Ega or CardIds.Vga, VgaAdapter: video == CardIds.Vga, XtIde: xtIde, Timing: PcBoards.Ibm5150.TimingOrDefault);

    /// <summary>Default jumpers of the multi-I/O card the built-in presets carry.</summary>
    private static readonly PcPortConfig Com1Default = new(0x3F8, 4), Lpt1Default = new(0x378, 7);

    private static PcAtHardware LegacyAt(bool vga) => new(DriveAType: 2, DriveBType: 4, HardDiskInstalled: false, VgaAdapter: vga);

    public static TheoryData<string, string, string> XtBasic()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var preset in PcModuleConfigurations.Basic.Where(p => p.BoardKey is not (PcBoards.Ibm5170Key or PcBoards.Generic386Key or PcBoards.Generic486Key)))
            data.Add(preset.Id, preset.Components[0].ComponentId, preset.BoardKey);
        return data;
    }

    [Theory]
    [MemberData(nameof(XtBasic))]
    public void Xt_BasicPreset_EqualsTheRecordTheOldProfileBuilt(string id, string video, string board)
    {
        var check = PcStartCheck.Run(PcModuleConfigurations.FindBasic(id)!);

        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes.Concat(check.Gaps)));
        Assert.Equal(LegacyXt(video, xtIde: false) with
        {
            ExactTiming = true,
            XtIdeRomAddress = PcHardwareMapper.DefaultXtIdeRomAddress,
            XtSwitches = board == PcBoards.Ibm5160Key
        }, check.Mapping!.Xt);
        Assert.Equal(board, check.Mapping.Board.Key);
    }

    [Fact]
    public void BasicXt_ExactTimingCanBeDisabled()
    {
        var config = PcModuleConfigurations.FindBasic("pc5150-cga")!;
        var fast = config with { Components = [.. config.Components.Where(c => c.ComponentId != CardIds.ExactTiming)] };
        Assert.True(Map(config).Xt!.ExactTiming);
        Assert.False(Map(fast).Xt!.ExactTiming);
    }

    [Fact]
    public void BasicPresets_AreSixteenWithNewIdsAndNoOldOnes()
    {
        Assert.Equal(16, PcModuleConfigurations.Basic.Count);
        Assert.Equal(16, PcModuleConfigurations.Basic.Select(p => p.Id).Distinct().Count());
        Assert.DoesNotContain(PcModuleConfigurations.Basic, p => p.Id.StartsWith("ibm-", StringComparison.Ordinal));
        Assert.NotNull(PcModuleConfigurations.FindBasic(PcModuleConfigurations.DefaultId));
        Assert.Null(PcModuleConfigurations.FindBasic("ibm-pc-5150-cga"));
        Assert.All(PcModuleConfigurations.Basic, p => Assert.True(PcStartCheck.Run(p).CanStart, p.Id));
    }

    [Theory]
    [InlineData("pc486sx-vga", "80486sx", 25_000_000L)]
    [InlineData("pc486dx-vga", "80486dx", 33_000_000L)]
    [InlineData("pc486dx2-vga", "80486dx2", 66_000_000L)]
    public void Generic486BasicPresets_ShouldMapToPc386HardwareWithExactCpuIdAndClock(string profileId, string expectedCpu, long expectedClockHz)
    {
        var configuration = PcModuleConfigurations.FindBasic(profileId)!;
        var check = PcStartCheck.Run(configuration);

        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes.Concat(check.Gaps)));
        Assert.Equal(PcBoards.Generic486Key, check.Mapping!.Board.Key);
        Assert.Equal(expectedCpu, check.Mapping.Cpu);
        Assert.Equal(expectedClockHz, check.Mapping.ClockHz);
        Assert.NotNull(check.Mapping.Pc386);
    }

    [Theory]
    [InlineData("pc5170-ega", false)]
    [InlineData("pc5170-vga", true)]
    public void At_BasicPreset_MapsTheOldAtRecord(string id, bool vga)
    {
        var mapping = PcStartCheck.Run(PcModuleConfigurations.FindBasic(id)!).Mapping!;

        Assert.Equal(LegacyAt(vga), mapping.At);
        Assert.Equal("80286", mapping.Cpu);
    }

    [Fact]
    public void Atlas286_IsAnExplicit5170BiosChoice()
    {
        var config = PcModuleConfigurations.FindBasic("pc5170-ega")! with { Parameters = new Dictionary<string, string> { ["bios"] = PcBoards.Atlas286Bios } };
        var check = PcStartCheck.Run(config);
        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes.Concat(check.Gaps)));
        Assert.NotNull(check.Mapping!.At);
    }

    [Theory]
    [MemberData(nameof(XtProfiles))]
    public void Xt_ProfileEquivalentConfigurationWithXtIde_EqualsTheOldRecord(string video, string preset)
    {
        // The XT-IDE ROM default (CA000) no longer overlaps the VGA BIOS (C0000-C95FF), so no card needs a jumper change.
        var mapped = Map(ProfileLike(preset, video)).Xt;

        Assert.Equal(LegacyXt(video, xtIde: true) with { XtIdeRomAddress = 0xCA000, XtSwitches = preset == PcBoards.Ibm5160Key }, mapped);
    }

    public static TheoryData<string, string> XtProfiles()
    {
        var data = new TheoryData<string, string>();
        foreach (var video in new[] { CardIds.Cga, CardIds.Mda, CardIds.Hercules, CardIds.Ega, CardIds.Vga })
            foreach (var preset in new[] { "ibm-pc-5150", "ibm-pc-5160" })
                data.Add(video, preset);
        return data;
    }

    [Theory]
    [InlineData(CardIds.Ega)]
    [InlineData(CardIds.Vga)]
    public void At_ProfileEquivalentConfiguration_EqualsTheOldRecord(string video)
    {
        var mapped = Map(ProfileLike("ibm-pc-5170", video, addDriveB1440: true)).At;

        Assert.Equal(LegacyAt(video == CardIds.Vga), mapped);
    }

    [Fact]
    public void Preset5150_AddsOnlyTheTilesTheBasicPresetsLeaveOut()
    {
        var mapped = Map(Preset("ibm-pc-5150"));

        Assert.Equal(LegacyXt(CardIds.Cga, xtIde: true) with { XtIdeRomAddress = 0xCA000, Com1 = true, Lpt1 = true, VirtMouse = true, Cassette = true, ExactTiming = true, Coprocessor = true, Com1Jumpers = Com1Default, Lpt1Jumpers = Lpt1Default }, mapped.Xt);
        Assert.Equal("8088", mapped.Cpu);
        Assert.Equal(PcMachine.ClockHz, mapped.ClockHz);
        Assert.Null(mapped.At);
    }

    [Fact]
    public void Preset5160_UsesXtSwitchWiring()
    {
        Assert.Equal(Map(Preset("ibm-pc-5150")).Xt! with { XtSwitches = true }, Map(Preset("ibm-pc-5160")).Xt);
    }

    [Fact]
    public void Preset5170_AddsOnlyTheTilesTheBasicPresetsLeaveOut()
    {
        var mapped = Map(Preset("ibm-pc-5170"));

        Assert.Equal(LegacyAt(vga: false) with { DriveB = false, DriveBType = null, Com1 = true, VirtMouse = true, Coprocessor = true, Lpt1 = true, Com1Jumpers = Com1Default, Lpt1Jumpers = Lpt1Default }, mapped.At);
        Assert.Equal("80286", mapped.Cpu);
        Assert.Equal(PcAtMachine.ClockHz, mapped.ClockHz);
        Assert.Null(mapped.Xt);
    }

    [Fact]
    public void StartCheck_RefusesWhatTheRecordsCannotDo_AndTellsWhat()
    {
        var ps2 = PcStartCheck.Run(Preset("ibm-ps2-30"));
        Assert.True(ps2.CanStart, string.Join(", ", ps2.InvalidCodes.Concat(ps2.Gaps))); // MCGA maps to McgaAdapter (T15 stage 1b)
        Assert.DoesNotContain(PcMappingGaps.Mcga, ps2.Gaps);
        Assert.DoesNotContain(PcMappingGaps.Clock, ps2.Gaps); // 8 MHz on an XT-class board is no gap

        var ps286 = PcStartCheck.Run(Preset("ibm-ps2-30-286"));
        Assert.True(ps286.CanStart, string.Join(", ", ps286.InvalidCodes.Concat(ps286.Gaps))); // 10 MHz is no gap any more (T15 stage 2)

        var withBios = PcStartCheck.Run(PcModuleConfigurations.FindBasic("pc5150-cga")! with { Parameters = new Dictionary<string, string> { ["bios"] = "x/y.rom" } });
        Assert.False(withBios.CanStart); // the validator or the "bios" gap: either way a BIOS file other than the fixed one is never used silently
    }

    [Fact]
    public void StartCheck_ReportsValidatorCodes()
    {
        var config = PcModuleConfigurations.FindBasic("pc5150-cga")! with { Components = [.. PcModuleConfigurations.FindBasic("pc5150-cga")!.Components, new PlacedComponent(CardIds.Mcga)] };

        var check = PcStartCheck.Run(config);

        Assert.False(check.CanStart);
        Assert.NotEmpty(check.InvalidCodes);
    }

    [Fact]
    public void Catalog_HasBoardsOfXtAtPs2And386()
    {
        Assert.NotNull(PcModuleConfigurations.Catalog.Board(PcBoards.Ibm5160Key));
        Assert.NotNull(PcModuleConfigurations.Catalog.Board(PcBoards.Ibm5170Key));
        Assert.NotNull(PcModuleConfigurations.Catalog.Board(PcBoards.Generic386Key));
    }

    [Fact]
    public void At_HardDiskIsInstalledOnlyWhenTheCallerFoundTheImage()
    {
        Assert.False(Map(Preset("ibm-pc-5170"), image: false).At!.HardDiskInstalled);
        Assert.True(Map(Preset("ibm-pc-5170"), image: true).At!.HardDiskInstalled);
    }

    [Fact]
    public void Xt_ParametersChangeRamAndBoardChoices()
    {
        var config = Preset("ibm-pc-5160") with { Parameters = new Dictionary<string, string> { ["cpu"] = "8086", ["ram"] = "256" } };

        var mapped = Map(config);

        Assert.Equal(256, mapped.Xt!.RamKb);
        Assert.Equal("8086", mapped.Cpu);
        Assert.Equal(640, PcHardwareMapper.ToXt(config.WithNumberParameter(MachineConfiguration.RamParameter, 999), PcBoards.Ibm5160).RamKb); // not on the board's list: board default
    }

    [Fact]
    public void Xt_PeripheralsAndCards_AreMapped()
    {
        var config = Preset("ibm-pc-5150-sb");

        var hardware = Map(config).Xt!;

        Assert.True(hardware.SoundBlaster);
        Assert.False(hardware.AdLib);
        Assert.Equal(0xCA000, hardware.XtIdeRomAddress);

        var rom = config with { Components = [.. config.Components.Select(c => c.ComponentId == CardIds.Hdc ? c with { Settings = new Dictionary<string, string> { ["rom"] = "0xD0000" } } : c)] };
        Assert.Equal(0xD0000, Map(rom).Xt!.XtIdeRomAddress);
    }

    [Fact]
    public void PresetWithNonDefaultJumper_MapsItWithoutAGap()
    {
        var mapping = Map(Preset("ibm-pc-5150-sb")); // lpt.port 0x278

        Assert.DoesNotContain(PcMappingGaps.Jumpers, mapping.Gaps);
        Assert.Equal(new PcPortConfig(0x278, 5), mapping.Xt!.Lpt1Jumpers);
    }

    [Fact]
    public void Gaps_AreReportedInsteadOfFaked()
    {
        Assert.DoesNotContain(PcMappingGaps.Coprocessor, Map(Preset("ibm-pc-5150")).Gaps); // PcHardware.Coprocessor carries the 8087 now
        Assert.Contains(PcMappingGaps.AtPeripherals, Map(Preset("ibm-pc-5170")).Gaps); // cassette: no field on PcAtHardware
        Assert.Contains(PcMappingGaps.FdcAtCompatible, Map(Preset("ibm-pc-5160-gladisk")).Gaps);
        Assert.DoesNotContain(PcMappingGaps.Network, PcHardwareMapper.Gaps(Preset("generic-pc-386"), PcBoards.Generic386)); // T16 stage 4: the NE2000 maps with net-none
        var at = Preset("ibm-pc-5170");
        Assert.DoesNotContain(PcMappingGaps.Network, PcHardwareMapper.Gaps(at with { Components = [.. at.Components, new PlacedComponent(CardIds.Ne2000, "slot7")] }, PcBoards.Ibm5170)); // AT boards map it too
        var xt = Preset("ibm-pc-5160");
        var xtWithCard = xt with { Components = [.. xt.Components, new PlacedComponent(CardIds.Ne2000, "slot7", Settings: new Dictionary<string, string> { ["irq"] = "11" })] };
        var xtGaps = PcHardwareMapper.Gaps(xtWithCard, PcBoards.Ibm5160);
        Assert.Contains(PcMappingGaps.Network, xtGaps); // the XT records have no NE2000
        Assert.Contains(PcMappingGaps.Jumpers, xtGaps); // and so nowhere to put its jumpers
    }

    [Theory]
    [InlineData("ibm-ps2-30-286")]
    [InlineData("ibm-ps2-50")]
    [InlineData("ibm-ps2-60")]
    public void Ps2AtPresets_HaveNoGap_AndMapTo10MegahertzAtHardwareWithPlanarParts(string preset)
    {
        var mapping = Map(Preset(preset), image: true);
        var hardware = mapping.At!;

        Assert.Empty(mapping.Gaps);
        Assert.True(PcStartCheck.Run(Preset(preset)).CanStart);
        Assert.Equal("80286", mapping.Cpu);
        Assert.Equal(10_000_000, mapping.ClockHz);
        Assert.True(hardware.VgaAdapter && hardware.EgaAdapter);
        Assert.Equal(4, hardware.DriveAType); // planar 1.44 MB
        Assert.False(hardware.DriveB);
        Assert.True(hardware.HardDiskInstalled);
        Assert.True(hardware.Com1 && hardware.VirtMouse);
        Assert.False(hardware.SerialMouse);
        Assert.True(hardware.Lpt1);
        Assert.True(hardware.Coprocessor);
        Assert.True(hardware.SystemControlPortA); // port 92h is a PS/2 planar part
    }

    [Fact]
    public void The5170_HasNoPort92_AndStaysAtSixMegahertz()
    {
        var mapping = Map(Preset("ibm-pc-5170"));

        Assert.Equal(PcAtMachine.ClockHz, mapping.ClockHz);
        Assert.False(mapping.At!.SystemControlPortA);
        Assert.True(mapping.At.Lpt1); // its parallel card is a bare LPT1 now, no longer a gap
    }

    [Fact]
    public void AtBoard_StillRefusesAPrinterOrCovoxOnLpt1()
    {
        var config = Preset("ibm-ps2-50");
        config = config with
        {
            Components = [.. config.Components.Select(c => c.ComponentId == CardIds.PlanarParallel
                ? c with { Attachments = new Dictionary<string, PlacedAttachment> { ["port"] = new(AttachmentIds.ParallelPrinter) } }
                : c)],
        };

        Assert.Contains(PcMappingGaps.AtPeripherals, PcHardwareMapper.Gaps(config, PcBoards.Ps2Model50));
    }

    [Theory]
    [InlineData("ibm-ps2-25")]
    [InlineData("ibm-ps2-30")]
    public void Ps2XtPresets_MapTheMcgaCardToTheMcgaAdapter_WithNoGap(string preset)
    {
        var check = PcStartCheck.Run(Preset(preset));

        Assert.Empty(Map(Preset(preset)).Gaps);
        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes.Concat(check.Gaps)));
        Assert.True(Map(Preset(preset)).Xt!.McgaAdapter);
    }

    [Fact]
    public void Mcga_OnAnAtBoard_IsStillAGap()
    {
        var config = Preset("ibm-ps2-50") with { Components = [.. Preset("ibm-ps2-50").Components, new PlacedComponent(CardIds.Mcga)] };

        Assert.Contains(PcMappingGaps.Mcga, PcHardwareMapper.Gaps(config, PcBoards.Ps2Model50));
    }

    [Theory]
    [InlineData("ibm-ps2-25")]
    [InlineData("ibm-ps2-30")]
    public void Ps2XtPresets_MapTo8MegahertzHardwareWithPlanarParts(string preset)
    {
        var mapping = Map(Preset(preset));
        var hardware = mapping.Xt!;

        Assert.Equal("8086", mapping.Cpu);
        Assert.False(hardware.Is8088);
        Assert.Equal(8_000_000, mapping.ClockHz);
        Assert.True(hardware.AtCompatibleFdc);
        Assert.True(hardware.Floppy35720);
        Assert.False(hardware.DriveB);
        Assert.True(hardware.Com1 && hardware.VirtMouse);
        Assert.False(hardware.SerialMouse);
        Assert.True(hardware.Lpt1);
        Assert.False(hardware.LptPrinter);
        Assert.False(hardware.Covox);
        Assert.True(hardware.XtIde);
        Assert.Equal(PcHardwareMapper.DefaultXtIdeRomAddress, hardware.XtIdeRomAddress);
        Assert.True(hardware.Coprocessor);
        Assert.True(hardware.ExactTiming);
        Assert.Equal(640, hardware.RamKb);
        Assert.True(hardware.McgaAdapter, "the video subsystem of the board is the MCGA");
    }

    [Fact]
    public void Ps2Xt_ClockAndRamFollowTheConfiguration()
    {
        var config = Preset("ibm-ps2-30").WithNumberParameter(MachineConfiguration.RamParameter, 512);

        Assert.Equal(512, Map(config).Xt!.RamKb);
        var invalidClock = config.WithNumberParameter(MachineConfiguration.ClockParameter, 12_345);
        Assert.Throws<PcMappingException>(() => Map(invalidClock));
        Assert.Equal(8_000_000, PcHardwareMapper.ClockHz(invalidClock, PcBoards.Ps2Model30));
    }

    [Fact]
    public void Ps2Xt_A720DriveOnAnotherControllerIsStillAGap()
    {
        var config = Preset("ibm-pc-5160") with
        {
            Components = [.. Preset("ibm-pc-5160").Components.Select(c => c.ComponentId == CardIds.Fdc
                ? c with { ComponentId = CardIds.FdcAt, Attachments = new Dictionary<string, PlacedAttachment> { ["driveA"] = new(AttachmentIds.Floppy35720) } }
                : c)],
        };

        var gaps = PcHardwareMapper.Gaps(config, PcBoards.Ibm5160);

        Assert.Contains(PcMappingGaps.Fdc720, gaps);
        Assert.Contains(PcMappingGaps.FdcAtCompatible, gaps);
    }

    [Fact]
    public void Xt5150_StaysAtItsOwnClock_NoFloppy35_NoAtFdc()
    {
        var mapping = Map(Preset("ibm-pc-5150"));

        Assert.Equal(PcMachine.ClockHz, mapping.ClockHz);
        Assert.False(mapping.Xt!.AtCompatibleFdc);
        Assert.False(mapping.Xt.Floppy35720);
    }

    [Fact]
    public void Ps2Preset30_MapsXtRecordWithPlanarPorts()
    {
        var mapped = Map(Preset("ibm-ps2-30"));

        Assert.Equal(8_000_000, mapped.ClockHz);
        Assert.True(mapped.Xt!.Com1 && mapped.Xt.Lpt1 && mapped.Xt.VirtMouse && mapped.Xt.XtIde);
        Assert.False(mapped.Xt.SerialMouse);
    }

    [Fact]
    public void Ps2Preset30_286_MapsAtRecordWithPlanarVga()
    {
        var mapped = Map(Preset("ibm-ps2-30-286"), image: true);

        Assert.True(mapped.At!.VgaAdapter && mapped.At.EgaAdapter && mapped.At.HardDiskInstalled);
        Assert.Equal((byte)4, mapped.At.DriveAType);
    }

    [Fact]
    public void Generic386_MapsToItsOwnRecord_WithTheCdRomAndTheNe2000Mapped()
    {
        var mapping = Map(Preset("generic-pc-386"));

        Assert.Equal("80386", mapping.Cpu);
        Assert.Null(mapping.Xt);
        Assert.Null(mapping.At);
        var hardware = mapping.Pc386!;
        Assert.Equal(16 * 1024 * 1024, hardware.RamBytes);
        Assert.True(hardware.VgaAdapter && hardware.EgaAdapter);
        Assert.True(hardware.SoundBlaster && hardware.Com1 && hardware.VirtMouse);
        Assert.False(hardware.SerialMouse || hardware.Ps2Mouse);
        Assert.True(hardware.Coprocessor); // the preset places the coprocessor tile; without it the 387 stays off
        Assert.Equal(20_000_000, mapping.ClockHz);
        Assert.DoesNotContain(PcMappingGaps.Network, mapping.Gaps);
        Assert.True(hardware.CdRom); // cd0 holds a cdrom-image: the ATAPI drive is fitted
        Assert.DoesNotContain(PcMappingGaps.CdRom, mapping.Gaps);
        var network = hardware.Network!; // the preset asks for SLIRP: the kind is kept, the card stays a cable to nowhere until the user allows it in the panel
        Assert.Equal("net-slirp", network.BackendKind);
        Assert.Equal(0x320, network.BasePort);
        Assert.Equal(10, network.Irq);
        Assert.Equal("net-slirp", PcHardwareMapper.RequestedNetworkBackend(Preset("generic-pc-386")));
    }

    [Fact]
    public void Ne2000_TakesPortIrqMacAndHubNameFromTheCardJumpersAndTheLanAttachment()
    {
        var preset = Preset("generic-pc-386");
        var components = preset.Components.Select(item => item.ComponentId != CardIds.Ne2000 ? item : item with
        {
            Settings = new Dictionary<string, string> { ["port"] = "0x320", ["irq"] = "11" },
            Attachments = new Dictionary<string, PlacedAttachment> { ["lan"] = new("net-hub", new Dictionary<string, string> { ["mac"] = "02:00:00:aa:bb:cc", ["hub"] = "x" }) },
        }).ToList();
        var configured = preset with { Components = components };

        var network = PcHardwareMapper.Network(configured)!;

        Assert.Equal((0x320, 11, "net-hub", "02:00:00:aa:bb:cc", "x"), (network.BasePort, network.Irq, network.BackendKind, network.MacAddress, network.HubName));
        Assert.Equal("net-hub", PcHardwareMapper.RequestedNetworkBackend(configured));
        var basic = PcModuleConfigurations.FindBasic("pc386-vga")!; // no other card with a changed jumper
        var withCard = basic with { Components = [.. basic.Components, components.Single(item => item.ComponentId == CardIds.Ne2000)] };
        Assert.DoesNotContain(PcMappingGaps.Jumpers, PcHardwareMapper.Gaps(withCard, PcBoards.Generic386)); // port and IRQ are expressed on the 386 board
    }

    [Fact]
    public void WithoutTheCard_ThereIsNoNetwork()
    {
        var preset = Preset("generic-pc-386");
        var without = preset with { Components = preset.Components.Where(item => item.ComponentId != CardIds.Ne2000).ToList() };

        Assert.Null(PcHardwareMapper.Network(without));
        Assert.Null(PcHardwareMapper.RequestedNetworkBackend(without));
    }

    [Fact]
    public void Generic386Preset_StartsInFull_WithTheSoundBlasterJumpersMapped()
    {
        var check = PcStartCheck.Run(Preset("generic-pc-386"));

        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes.Concat(check.Gaps)));
        Assert.DoesNotContain(PcMappingGaps.Jumpers, check.Gaps);
        Assert.Equal(new SoundBlasterConfig(0x220, 5, 1), check.Mapping!.Pc386!.SoundBlasterJumpers); // the preset sets IRQ 5
    }

    [Fact]
    public void SoundBlasterJumpers_AreMappedWithoutAGap()
    {
        var preset = Preset("generic-pc-386");
        var components = preset.Components.Select(item => item.ComponentId != CardIds.SoundBlaster ? item : item with
        {
            Settings = new Dictionary<string, string> { ["port"] = "0x240", ["irq"] = "3", ["dma"] = "3" },
        }).ToList();
        var configured = preset with { Components = components };

        Assert.Equal(new SoundBlasterConfig(0x240, 3, 3), PcHardwareMapper.SoundBlasterJumpers(configured));
        Assert.DoesNotContain(PcMappingGaps.Jumpers, PcHardwareMapper.Gaps(configured, PcBoards.Generic386));
        Assert.Null(PcHardwareMapper.SoundBlasterJumpers(preset with { Components = preset.Components.Where(item => item.ComponentId != CardIds.SoundBlaster).ToList() }));
    }

    [Fact]
    public void Generic386Basic_HasNoGaps_AndTheCoprocessorIsOff()
    {
        var check = PcStartCheck.Run(PcModuleConfigurations.FindBasic("pc386-vga")!);

        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes.Concat(check.Gaps)));
        var hardware = check.Mapping!.Pc386!;
        Assert.False(hardware.Coprocessor);
        Assert.True(hardware.VgaAdapter && hardware.DriveB);
        Assert.Equal((byte)2, hardware.DriveAType);
        Assert.Equal((byte)4, hardware.DriveBType);
        Assert.False(hardware.SoundBlaster || hardware.Com1 || hardware.Ps2Mouse);
    }

    [Fact]
    public void Generic386_Coprocessor_IsOnlyFittedByTheTile()
    {
        var basic = PcModuleConfigurations.FindBasic("pc386-vga")!;
        var withTile = basic with { Components = [.. basic.Components, new PlacedComponent(CardIds.Coprocessor)] };

        Assert.True(PcHardwareMapper.Map(PcModuleConfigurations.Catalog, withTile).Pc386!.Coprocessor);
    }

    [Fact]
    public void UnknownBoard_IsRejected()
    {
        var config = Preset("ibm-pc-5150") with { BoardKey = "no-such-board" };

        var error = Assert.Throws<PcMappingException>(() => PcHardwareMapper.Map(PcCatalogs.Xt, config));
        Assert.Contains("no-such-board", error.Message);
    }

    [Fact]
    public void UnknownCard_IsRejected()
    {
        var config = Preset("ibm-pc-5150") with { Components = [.. Preset("ibm-pc-5150").Components, new PlacedComponent("no-such-card", "slot5")] };

        var error = Assert.Throws<PcMappingException>(() => Map(config));
        Assert.Contains("no-such-card", error.Message);
    }

    [Fact]
    public void ValidatorErrors_AreRejected()
    {
        var config = Preset("ibm-pc-5150") with { Components = [.. Preset("ibm-pc-5150").Components, new PlacedComponent(CardIds.Mcga)] }; // MCGA is not an XT board part

        var error = Assert.Throws<PcMappingException>(() => Map(config));
        Assert.Contains("invalid", error.Message);
    }

    [Fact]
    public void BiosPath_StaysInsideRomsDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "wpfapp4-bios-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "roms", "sub"));
        try
        {
            var roms = Path.Combine(root, "roms");
            File.WriteAllBytes(Path.Combine(roms, "sub", "bios.rom"), new byte[8192]);
            File.WriteAllBytes(Path.Combine(root, "secret.rom"), new byte[8192]);
            MachineConfiguration With(string value) => Preset("ibm-pc-5150") with { Parameters = new Dictionary<string, string> { ["bios"] = value } };

            Assert.Equal(Path.Combine(Path.GetFullPath(roms), "sub", "bios.rom"), PcHardwareMapper.BiosPath(roms, With("sub/bios.rom")));
            Assert.Null(PcHardwareMapper.BiosPath(roms, With("")));
            Assert.Null(PcHardwareMapper.BiosPath(roms, Preset("ibm-pc-5150")));
            Assert.Throws<ConfigurationFileException>(() => PcHardwareMapper.BiosPath(roms, With("../secret.rom")));
            Assert.Throws<ConfigurationFileException>(() => PcHardwareMapper.BiosPath(roms, With(Path.Combine(root, "secret.rom"))));
            Assert.Throws<ConfigurationFileException>(() => PcHardwareMapper.BiosPath(roms, With("sub/missing.rom")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EveryPreset_Maps()
    {
        foreach (var preset in PcPresets.All)
            Assert.NotNull(Map(preset));
    }

    [Fact]
    public void CdRomOnAnotherBoard_IsStillAGap_BecauseOnlyThe386HasTheAtapiDrive()
    {
        var at = PcModuleConfigurations.FindBasic("pc5170-ega")!;
        var withCd = at with
        {
            Components = [.. at.Components.Select(item => item.ComponentId != CardIds.FdcHdcAt ? item : item with
            {
                Attachments = new Dictionary<string, PlacedAttachment>(item.Attachments!) { ["cd0"] = new(AttachmentIds.CdRomImage) },
            })],
        };

        Assert.Contains(PcMappingGaps.CdRom, Map(withCd).Gaps);
    }

    [Fact]
    public void Win311Preset_ValidatesAndMapsCom1MouseAndCom2Host_WithoutGaps()
    {
        var preset = Preset("pc-386-win311");
        var check = PcStartCheck.Run(preset);

        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes.Concat(check.Gaps)));
        Assert.Empty(check.Gaps);
        var hardware = check.Mapping!.Pc386!;
        Assert.True(hardware.Com1);
        Assert.Equal(new PcPortConfig(0x3F8, 4), hardware.Com1Jumpers);
        Assert.True(hardware.Com2);
        Assert.Equal(new PcPortConfig(0x2F8, 3), hardware.Com2Jumpers);
        Assert.False(hardware.SerialMouse); // the preset uses the absolute mouse; COM1 stays free
        Assert.True(hardware.VirtMouse);
    }

    [Fact]
    public void VirtMouse_MapsOnAtAnd386Boards()
    {
        var atConfig = new MachineConfiguration(
            Id: "test-at-virtmouse",
            Name: "Test AT",
            BoardKey: PcBoards.Ibm5170Key,
            Components: [new PlacedComponent(CardIds.Ega, "slot1"), new PlacedComponent(CardIds.VirtMouse)],
            Parameters: new Dictionary<string, string> { ["ram"] = "2048", ["clock"] = "6000000", ["cpu"] = "80286" });

        var atMapping = Map(atConfig);
        Assert.NotNull(atMapping.At);
        Assert.True(atMapping.At!.VirtMouse);

        var config386 = new MachineConfiguration(
            Id: "test-386-virtmouse",
            Name: "Test 386",
            BoardKey: PcBoards.Generic386Key,
            Components: [new PlacedComponent(CardIds.Vga, "slot1"), new PlacedComponent(CardIds.VirtMouse)],
            Parameters: new Dictionary<string, string> { ["ram"] = "16384", ["clock"] = "20000000", ["cpu"] = "80386" });

        var mapping386 = Map(config386);
        Assert.NotNull(mapping386.Pc386);
        Assert.True(mapping386.Pc386!.VirtMouse);
    }

    [Fact]
    public void VirtMouse_MapsOnXtBoards()
    {
        var xtConfig = new MachineConfiguration(
            Id: "test-xt-virtmouse",
            Name: "Test XT",
            BoardKey: PcBoards.Ibm5150Key,
            Components: [new PlacedComponent(CardIds.Cga, "slot1"), new PlacedComponent(CardIds.VirtMouse)],
            Parameters: new Dictionary<string, string> { ["ram"] = "640", ["clock"] = "4772727", ["cpu"] = "8088" });

        var check = PcStartCheck.Run(xtConfig);
        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes.Concat(check.Gaps)));
        Assert.NotNull(check.Mapping?.Xt);
        Assert.True(check.Mapping!.Xt!.VirtMouse);
    }
}
