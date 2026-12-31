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
    [InlineData("c64", "Commodore 64")]
    [InlineData("amstrad", "Amstrad CPC")]
    [InlineData("msx", "MSX1")]
    [InlineData("zxspectrum", "ZX Spectrum")]
    [InlineData("atari800", "Atari 800")]
    [InlineData("trs80", "TRS-80")]
    [InlineData("vic20", "VIC-20")]
    [InlineData("plus4", "Plus/4")]
    [InlineData("pet", "PET")]
    [InlineData("zx80", "ZX80")]
    [InlineData("zx81", "ZX81")]
    public void BatchProfiles_ShouldDeserializeAndValidateWithNoErrors(string machineId, string machineName)
    {
        var folder = machineId switch
        {
            "c64" => "WpfApp4.Emu.Machines.C64",
            "amstrad" => "WpfApp4.Emu.Machines.Cpc",
            "msx" => "WpfApp4.Emu.Machines.Msx",
            "zxspectrum" => "WpfApp4.Emu.Machines.ZxSpectrum",
            "atari800" => "WpfApp4.Emu.Machines.Atari800",
            "trs80" => "WpfApp4.Emu.Machines.Trs80",
            "vic20" => "WpfApp4.Emu.Machines.Vic20",
            "plus4" => "WpfApp4.Emu.Machines.Plus4",
            "pet" => "WpfApp4.Emu.Machines.Pet",
            "zx80" => "WpfApp4.Emu.Machines.Zx80",
            "zx81" => "WpfApp4.Emu.Machines.Zx81",
            _ => throw new ArgumentException(machineId)
        };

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
