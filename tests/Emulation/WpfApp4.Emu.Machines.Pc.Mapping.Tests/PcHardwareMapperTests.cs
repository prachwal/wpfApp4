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

    private static readonly string[] ExtraTiles = [CardIds.MultiIo, PcTileIds.Cassette, PcTileIds.ExactTiming, PcTileIds.Coprocessor];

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

    public static TheoryData<string, string> XtProfiles()
    {
        var data = new TheoryData<string, string>();
        foreach (var profile in PcProfiles.All.Where(p => !p.IsAt))
            data.Add(profile.Id, profile.Model == PcModel.Pc5150 ? "ibm-pc-5150" : "ibm-pc-5160");
        return data;
    }

    [Theory]
    [MemberData(nameof(XtProfiles))]
    public void Xt_ProfileEquivalentConfiguration_EqualsPcProfilesHardware(string profileId, string preset)
    {
        var profile = PcProfiles.Find(profileId)!;
        var video = profile.Video.ToString().ToLowerInvariant();

        // A VGA BIOS (C0000-C95FF) overlaps the XT-IDE ROM at its default C8000, so the validator needs the ROM moved.
        var vga = profile.Video == PcVideoCard.Vga;
        var config = ProfileLike(preset, video);
        if (vga)
            config = config with { Components = [.. config.Components.Select(c => c.ComponentId == CardIds.Hdc ? c with { Settings = new Dictionary<string, string> { ["rom"] = "0xCA000" } } : c)] };

        var mapped = Map(config).Xt;

        Assert.Equal(PcProfiles.Hardware(profile, xtIde: true) with { XtIdeRomAddress = vga ? 0xCA000 : 0xC8000 }, mapped);
    }

    [Theory]
    [InlineData("ibm-pc-at-5170-ega", CardIds.Ega)]
    [InlineData("ibm-pc-at-5170-vga", CardIds.Vga)]
    public void At_ProfileEquivalentConfiguration_EqualsPcProfilesAtHardware(string profileId, string video)
    {
        var mapped = Map(ProfileLike("ibm-pc-5170", video, addDriveB1440: true)).At;

        Assert.Equal(PcProfiles.AtHardware(PcProfiles.Find(profileId)), mapped);
    }

    [Fact]
    public void Preset5150_AddsOnlyTheTilesPcProfilesDoesNotModel()
    {
        var profile = PcProfiles.Find("ibm-pc-5150-cga")!;

        var mapped = Map(Preset("ibm-pc-5150"));

        Assert.Equal(PcProfiles.Hardware(profile, xtIde: true) with { Com1 = true, Lpt1 = true, SerialMouse = true, Cassette = true, ExactTiming = true }, mapped.Xt);
        Assert.Equal("8088", mapped.Cpu);
        Assert.Equal(PcMachine.ClockHz, mapped.ClockHz);
        Assert.Null(mapped.At);
    }

    [Fact]
    public void Preset5160_EqualsPreset5150ApartFromBoard()
    {
        Assert.Equal(Map(Preset("ibm-pc-5150")).Xt, Map(Preset("ibm-pc-5160")).Xt);
    }

    [Fact]
    public void Preset5170_AddsOnlyTheTilesPcProfilesDoesNotModel()
    {
        var mapped = Map(Preset("ibm-pc-5170"));

        Assert.Equal(PcProfiles.AtHardware(PcProfiles.Find("ibm-pc-at-5170-ega")) with { DriveB = false, DriveBType = null, Com1 = true, SerialMouse = true, Coprocessor = true }, mapped.At);
        Assert.Equal("80286", mapped.Cpu);
        Assert.Equal(PcAtMachine.ClockHz, mapped.ClockHz);
        Assert.Null(mapped.Xt);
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
        var config = Preset("ibm-pc-5160") with { RamKb = 256, Parameters = new Dictionary<string, string> { ["cpu"] = "8086" } };

        var mapped = Map(config);

        Assert.Equal(256, mapped.Xt!.RamKb);
        Assert.Equal("8086", mapped.Cpu);
        Assert.Equal(640, PcHardwareMapper.ToXt(config with { RamKb = 999 }, PcBoards.Ibm5160).RamKb); // not on the board's list: board default
    }

    [Fact]
    public void Xt_PeripheralsAndCards_AreMapped()
    {
        var config = Preset("ibm-pc-5150-sb");

        var hardware = Map(config).Xt!;

        Assert.True(hardware.SoundBlaster);
        Assert.False(hardware.AdLib);
        Assert.Equal(0xC8000, hardware.XtIdeRomAddress);

        var rom = config with { Components = [.. config.Components.Select(c => c.ComponentId == CardIds.Hdc ? c with { Settings = new Dictionary<string, string> { ["rom"] = "0xD0000" } } : c)] };
        Assert.Equal(0xD0000, Map(rom).Xt!.XtIdeRomAddress);
    }

    [Fact]
    public void PresetWithNonDefaultJumper_ReportsJumperGap()
    {
        Assert.Contains(PcMappingGaps.Jumpers, Map(Preset("ibm-pc-5150-sb")).Gaps); // lpt.port 0x278
        Assert.DoesNotContain(PcMappingGaps.Jumpers, Map(Preset("ibm-pc-5150")).Gaps);
    }

    [Fact]
    public void Gaps_AreReportedInsteadOfFaked()
    {
        Assert.Contains(PcMappingGaps.Coprocessor, Map(Preset("ibm-pc-5150")).Gaps);
        Assert.Contains(PcMappingGaps.AtPeripherals, Map(Preset("ibm-pc-5170")).Gaps); // cassette: no field on PcAtHardware
        Assert.Contains(PcMappingGaps.FdcAtCompatible, Map(Preset("ibm-pc-5160-gladisk")).Gaps);
        Assert.Contains(PcMappingGaps.Network, PcHardwareMapper.Gaps(Preset("generic-pc-386"), PcBoards.Generic386));
    }

    [Theory]
    [InlineData("ibm-ps2-25", PcMappingGaps.Clock, PcMappingGaps.Mcga)]
    [InlineData("ibm-ps2-30", PcMappingGaps.Clock, PcMappingGaps.Mcga)]
    [InlineData("ibm-ps2-30", PcMappingGaps.Fdc720, PcMappingGaps.Mcga)]
    [InlineData("ibm-ps2-30-286", PcMappingGaps.Clock, PcMappingGaps.Clock)]
    [InlineData("ibm-ps2-50", PcMappingGaps.Clock, PcMappingGaps.Clock)]
    public void Ps2Presets_ReportEightAndTenMegahertzMcgaAnd720KGaps(string preset, string first, string second)
    {
        var gaps = Map(Preset(preset)).Gaps;

        Assert.Contains(first, gaps);
        Assert.Contains(second, gaps);
    }

    [Fact]
    public void Ps2Preset30_MapsXtRecordWithPlanarPorts()
    {
        var mapped = Map(Preset("ibm-ps2-30"));

        Assert.Equal(8_000_000, mapped.ClockHz);
        Assert.True(mapped.Xt!.Com1 && mapped.Xt.Lpt1 && mapped.Xt.SerialMouse && mapped.Xt.XtIde);
    }

    [Fact]
    public void Ps2Preset30_286_MapsAtRecordWithPlanarVga()
    {
        var mapped = Map(Preset("ibm-ps2-30-286"), image: true);

        Assert.True(mapped.At!.VgaAdapter && mapped.At.EgaAdapter && mapped.At.HardDiskInstalled);
        Assert.Equal((byte)4, mapped.At.DriveAType);
    }

    [Fact]
    public void Generic386_IsRefused_NoRecordYet()
    {
        var error = Assert.Throws<PcMappingException>(() => Map(Preset("generic-pc-386")));
        Assert.Contains("80386", error.Message);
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
    public void EveryXtAndAtPreset_Maps()
    {
        foreach (var preset in PcPresets.All.Where(p => p.BoardKey != PcBoards.Generic386Key))
            Assert.NotNull(Map(preset));
    }
}
