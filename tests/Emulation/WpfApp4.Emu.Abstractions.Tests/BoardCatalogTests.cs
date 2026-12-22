using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class BoardCatalogTests
{
    private static BoardSpec Board() => new("retro", "Retro", [], [64], 64, [1000000], 1000000,
        Parameters:
        [
            new("romSet", "ROM", ParameterKind.RomSet, [], "original"),
            new("region", "Region", ParameterKind.Choice, [new("pal", "PAL"), new("ntsc", "NTSC")], "pal"),
            new("bios", "BIOS", ParameterKind.Choice, [new("", "Default")], "", Files: new("retro", "*.rom"))
        ],
        RomSets: [new("original", "Original", null, [new("basic", ["retro/basic.rom", "alternate/basic.rom"]), new("kernal", ["retro/kernal.rom"])])]);

    [Fact]
    public void BoardSection_RoundTripsParametersAndRomSets()
    {
        var json = BoardCatalog.SerializeBoard(Board());
        var board = BoardCatalog.ParseBoard(json);
        Assert.Equal(json, BoardCatalog.SerializeBoard(board));
        Assert.Equal("original", Assert.Single(board.RomSetList).Id);
        Assert.Equal(5, board.ParameterList.Count);
        Assert.Same(board, new BoardCatalog([board]).Find("RETRO"));
        Assert.Contains("\"romSets\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"board\":null}")]
    [InlineData("{\"board\":{")]
    [InlineData("{\"board\":{},\"board\":{}}")]
    public void InvalidBoardSections_AreRejected(string json) =>
        Assert.Throws<ConfigurationFileException>(() => BoardCatalog.ParseBoard(json));

    [Fact]
    public void OversizedBoard_IsRejected()
    {
        Assert.Throws<ConfigurationFileException>(() => BoardCatalog.ParseBoard(new string(' ', ConfigurationFile.MaxBytes + 1)));
    }

    [Fact]
    public void JsonRomSet_ValidatesThroughCatalog()
    {
        const string json = """
            {
              "board": {
                "key": "retro", "displayName": "Retro", "slots": [],
                "ramKb": [64], "defaultRamKb": 64, "clocksHz": [1000000], "defaultClockHz": 1000000,
                "parameters": [{ "key": "romSet", "label": "ROM", "kind": "romSet", "options": [], "default": "original" }],
                "romSets": [{ "id": "original", "label": "Original", "files": [{ "role": "basic", "paths": ["retro/basic.rom"] }] }]
              }
            }
            """;
        var board = BoardCatalog.ParseBoard(json);
        var catalog = new ConfigurationCatalog("retro", [board], [], [], []);
        var config = new MachineConfiguration("test", "Test", "retro", [],
            Parameters: new Dictionary<string, string> { ["romSet"] = "missing" });
        Assert.Equal("romset-unknown", Assert.Single(new ConfigurationValidator(catalog).Validate(config).Issues).Code);
    }

    [Fact]
    public void InvalidRomDefinitions_AreRejected()
    {
        var board = Board();
        Assert.Throws<ConfigurationFileException>(() => BoardCatalog.SerializeBoard(board with
        {
            RomSets = [new("original", "Original", null, [new("basic", ["../outside.rom"])])]
        }));
        Assert.Throws<ConfigurationFileException>(() => BoardCatalog.SerializeBoard(board with
        {
            RomSets = [new("original", "Original", null, [new("basic", ["a"]), new("basic", ["b"])])]
        }));
        Assert.Throws<ConfigurationFileException>(() => BoardCatalog.SerializeBoard(board with { RomSets = [] }));
    }

    [Fact]
    public void Validation_SeparatesUnknownValuesFromMissingFilesAtStart()
    {
        var root = Directory.CreateTempSubdirectory("wpfapp4-romsets-test-");
        try
        {
            var board = Board();
            var boards = new BoardCatalog([board]);
            var roms = new RomSetCatalog(boards, root.FullName);
            var catalog = new ConfigurationCatalog("retro", [board], [], [], []);
            var validator = new ConfigurationValidator(catalog);
            var config = new MachineConfiguration("test", "Test", "retro", []);
            Assert.True(validator.Validate(config).IsValid);
            var missing = Assert.Single(validator.ValidateForStart(config, roms).Issues);
            Assert.Equal("romset-missing", missing.Code);
            Assert.Equal("romSet", missing.ParameterKey);
            Assert.Null(roms.Check("retro", "unknown"));
            Assert.Empty(roms.Status("unknown"));
            Directory.CreateDirectory(Path.Combine(root.FullName, "alternate"));
            File.WriteAllBytes(Path.Combine(root.FullName, "alternate", "basic.rom"), [1]);
            Directory.CreateDirectory(Path.Combine(root.FullName, "retro"));
            File.WriteAllBytes(Path.Combine(root.FullName, "retro", "kernal.rom"), [2]);
            Assert.True(Assert.Single(roms.Status("retro")).IsAvailable);
            Assert.True(validator.ValidateForStart(config, roms).IsValid);
            var invalid = config with { Parameters = new Dictionary<string, string> { ["romSet"] = "other", ["region"] = "secam", ["unknown"] = "x" } };
            Assert.Equal(["romset-unknown", "parameter-value", "parameter-unknown"], validator.Validate(invalid).Issues.Select(issue => issue.Code));
            Assert.Equal(3, validator.ValidateForStart(invalid, roms).Issues.Count);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void FileParameters_AcceptOnlyMatchingRelativePaths()
    {
        var board = Board();
        var catalog = new ConfigurationCatalog("retro", [board], [], [], []);
        var config = new MachineConfiguration("test", "Test", "retro", []);
        var edit = ConfigurationEdits.SetParameter(catalog, config, "bios", "retro/custom.rom");
        Assert.True(edit.Ok);
        Assert.True(new ConfigurationValidator(catalog).Validate(edit.Configuration!).IsValid);
        Assert.False(ConfigurationEdits.SetParameter(catalog, config, "bios", "retro/../other.rom").Ok);
        Assert.False(ConfigurationEdits.SetParameter(catalog, config, "bios", "retro/file.bin").Ok);
    }

    [Fact]
    public void ConfigurationFile_PreservesRomSelection()
    {
        var config = new MachineConfiguration("test", "Test", "retro", [], Parameters: new Dictionary<string, string> { ["romSet"] = "original" });
        var parsed = ConfigurationFile.Parse(ConfigurationFile.Serialize(config));
        Assert.Equal("original", parsed.Parameter("romSet"));
        Assert.True(new ConfigurationValidator(new ConfigurationCatalog("retro", [Board()], [], [], [])).Validate(parsed).IsValid);
    }
}
