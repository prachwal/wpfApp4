using WpfApp4.Emu.Abstractions.Keyboard;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class KeyboardProfileTests
{
    [Fact]
    public void AtomReferenceProfile_ShouldDeserializeAndValidateWithNoErrorsOrWarnings()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "..",
            "src", "Emulation", "WpfApp4.Emu.Machines.Atom", "Keyboard", "atom.physical-default.json"));
        Assert.True(File.Exists(path), $"Missing Atom profile: {path}");

        var profile = KeyboardProfileSerializer.Deserialize(File.ReadAllText(path));
        var result = KeyboardProfileSerializer.Validate(profile);

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Empty(result.Warnings);
        Assert.Equal("atom", profile.MachineId);
        Assert.Equal(10, profile.Matrix?.Columns);
        Assert.Equal(6, profile.Matrix?.Rows);
    }

    [Theory]
    [InlineData("c64", "Commodore 64", "WpfApp4.Emu.Machines.C64")]
    [InlineData("amstrad", "Amstrad CPC", "WpfApp4.Emu.Machines.Cpc")]
    [InlineData("msx", "MSX1", "WpfApp4.Emu.Machines.Msx")]
    [InlineData("zxspectrum", "ZX Spectrum", "WpfApp4.Emu.Machines.ZxSpectrum")]
    [InlineData("atari800", "Atari 800", "WpfApp4.Emu.Machines.Atari800")]
    [InlineData("trs80", "TRS-80", "WpfApp4.Emu.Machines.Trs80")]
    [InlineData("vic20", "VIC-20", "WpfApp4.Emu.Machines.Vic20")]
    [InlineData("plus4", "Plus/4", "WpfApp4.Emu.Machines.Plus4")]
    [InlineData("pet", "PET", "WpfApp4.Emu.Machines.Pet")]
    [InlineData("zx80", "ZX80", "WpfApp4.Emu.Machines.Zx80")]
    [InlineData("zx81", "ZX81", "WpfApp4.Emu.Machines.Zx81")]
    [InlineData("kaypro", "Kaypro II", "WpfApp4.Emu.Machines.Kaypro")]
    [InlineData("pc", "IBM PC", "WpfApp4.Emu.Machines.Pc")]
    [InlineData("macintosh", "Macintosh", "WpfApp4.Emu.Machines.Macintosh")]
    [InlineData("atarist", "Atari ST", "WpfApp4.Emu.Machines.AtariSt")]
    [InlineData("applelisa", "Apple Lisa", "WpfApp4.Emu.Machines.AppleLisa")]
    [InlineData("amiga", "Amiga", "WpfApp4.Emu.Machines.Amiga")]
    [InlineData("x68000", "X68000", "WpfApp4.Emu.Machines.X68000")]
    [InlineData("coco", "CoCo", "WpfApp4.Emu.Machines.CoCo")]
    [InlineData("mtx", "Memotech MTX", "WpfApp4.Emu.Machines.Mtx")]
    [InlineData("sordm5", "Sord M5", "WpfApp4.Emu.Machines.SordM5")]
    [InlineData("svi", "SVI-318/328", "WpfApp4.Emu.Machines.Svi")]
    [InlineData("creativision", "CreatiVision", "WpfApp4.Emu.Machines.CreatiVision")]
    [InlineData("bbcmicro", "BBC Micro", "WpfApp4.Emu.Machines.BbcMicro")]
    [InlineData("einstein", "Tatung Einstein", "WpfApp4.Emu.Machines.Einstein")]
    [InlineData("oric", "Oric-1/Atmos", "WpfApp4.Emu.Machines.Oric")]
    [InlineData("sinclairql", "Sinclair QL", "WpfApp4.Emu.Machines.SinclairQl")]
    [InlineData("c128", "Commodore 128", "WpfApp4.Emu.Machines.C128")]
    [InlineData("apple1", "Apple I", "WpfApp4.Emu.Machines.Apple1")]
    [InlineData("apple2", "Apple II", "WpfApp4.Emu.Machines.Apple2")]
    [InlineData("apple2e", "Apple IIe", "WpfApp4.Emu.Machines.Apple2e")]
    [InlineData("console1802", "CDP1802 Console", "WpfApp4.Emu.Machines.Console1802")]
    [InlineData("console6502", "6502 Console", "WpfApp4.Emu.Machines.Console6502")]
    [InlineData("console68000", "68000 Console", "WpfApp4.Emu.Machines.Console68000")]
    [InlineData("cpm", "CP/M", "WpfApp4.Emu.Machines.Cpm")]
    public void BatchProfiles_ShouldDeserializeAndValidateWithNoErrors(string machineId, string machineName, string folder)
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "..",
            "src", "Emulation", folder, "Keyboard", $"{machineId}.physical-default.json"));
        Assert.True(File.Exists(path), $"Missing profile for {machineName}: {path}");

        var profile = KeyboardProfileSerializer.Deserialize(File.ReadAllText(path));
        var result = KeyboardProfileSerializer.Validate(profile);

        Assert.True(result.IsValid, $"{machineName} validation failed: {string.Join("; ", result.Errors)}");
        Assert.Empty(result.Warnings);
        Assert.Equal(machineId, profile.MachineId);
        Assert.True(profile.GuestKeys.Count >= 35, $"{machineName} has only {profile.GuestKeys.Count} guestKeys — stub profiles are not allowed.");
    }

    [Theory]
    [InlineData("cosmacvip", "COSMAC VIP", "WpfApp4.Emu.Machines.CosmacVip", 16)]
    [InlineData("gameboy", "Game Boy", "WpfApp4.Emu.Machines.GameBoy", 8)]
    [InlineData("nes", "NES", "WpfApp4.Emu.Machines.Nes", 8)]
    [InlineData("mastersystem", "Master System", "WpfApp4.Emu.Machines.MasterSystem", 7)]
    [InlineData("sg1000", "SG-1000", "WpfApp4.Emu.Machines.Sg1000", 6)]
    [InlineData("megadrive", "Mega Drive", "WpfApp4.Emu.Machines.MegaDrive", 8)]
    [InlineData("colecovision", "ColecoVision", "WpfApp4.Emu.Machines.ColecoVision", 18)]
    [InlineData("atari5200", "Atari 5200", "WpfApp4.Emu.Machines.Atari5200", 21)]
    public void ConsoleGamepadProfiles_ShouldDeserializeAndValidateWithExactButtonCounts(string machineId, string machineName, string folder, int expectedCount)
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "..",
            "src", "Emulation", folder, "Keyboard", $"{machineId}.physical-default.json"));
        Assert.True(File.Exists(path), $"Missing console profile for {machineName}: {path}");

        var profile = KeyboardProfileSerializer.Deserialize(File.ReadAllText(path));
        var result = KeyboardProfileSerializer.Validate(profile);

        Assert.True(result.IsValid, $"{machineName} validation failed: {string.Join("; ", result.Errors)}");
        Assert.Empty(result.Warnings);
        Assert.Equal(machineId, profile.MachineId);
        Assert.Equal(expectedCount, profile.GuestKeys.Count);
    }

    [Fact]
    public void Validate_ShouldDetectInvalidSchemaDuplicateKeysOutOfRangeAndDuplicateChords()
    {
        var invalid = new KeyboardProfile
        {
            SchemaVersion = 99,
            MachineId = "",
            ProfileId = "bad",
            Matrix = new KeyboardMatrixLayout(2, 2),
            GuestKeys =
            [
                new GuestKeyDefinition { Id = "A", Label = "A", Hardware = new GuestKeyHardware { Kind = "matrix", Column = 0, Row = 0 } },
                new GuestKeyDefinition { Id = "A", Label = "A2", Hardware = new GuestKeyHardware { Kind = "matrix", Column = 5, Row = 0 } }
            ],
            Bindings =
            [
                new KeyboardBinding { HostKey = "NotAKey", Modifiers = [], GuestKeys = ["MISSING"] },
                new KeyboardBinding { HostKey = "A", Modifiers = ["Shift"], GuestKeys = ["A"] },
                new KeyboardBinding { HostKey = "A", Modifiers = ["Shift"], GuestKeys = ["A"] }
            ]
        };

        var result = KeyboardProfileSerializer.Validate(invalid);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("schemaVersion", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("machineId", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("Duplicate guest key", StringComparison.Ordinal));
        Assert.Contains(result.Errors, e => e.Contains("outside 2x2", StringComparison.Ordinal));
        Assert.Contains(result.Errors, e => e.Contains("unknown hostKey", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("unknown guest key", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("Duplicate binding", StringComparison.Ordinal));
    }
}
