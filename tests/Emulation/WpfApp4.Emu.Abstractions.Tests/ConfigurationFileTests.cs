using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Abstractions.Tests;

/// <summary>Format pliku konfiguracji: odczyt i zapis schematu 2, odrzucanie schematów 1 i 3, limity i zapis atomowy.</summary>
public sealed class ConfigurationFileTests
{
    private const string MinimalV2 = """{"schema":2,"id":"t","name":"T","boardKey":"xt","components":[]}""";

    [Fact]
    public void RoundTrip()
    {
        var original = new MachineConfiguration("rt", "Round trip", "xt",
            [
                new PlacedComponent("cga", "slot1"),
                new PlacedComponent("fdc", "slot2", Attachments: new Dictionary<string, PlacedAttachment>
                {
                    ["driveA"] = new("floppy-525-360"),
                }),
                new PlacedComponent("sb", "slot3", Settings: new Dictionary<string, string> { ["port"] = "0x220" }),
            ],
            RamKb: 640);

        var text = ConfigurationFile.Serialize(original);
        var parsed = ConfigurationFile.Parse(text);

        Assert.Equal(ConfigurationFile.Schema, parsed.Schema);
        Assert.Equal("rt", parsed.Id);
        Assert.Equal(3, parsed.Components.Count);
        Assert.Equal("floppy-525-360", parsed.Find("fdc")!.Attachments!["driveA"].AttachmentId);
        Assert.Equal("0x220", parsed.Find("sb")!.Settings!["port"]);
        Assert.Equal(text, ConfigurationFile.Serialize(parsed));
    }

    [Fact]
    public void Schema1_RejectedWithHint()
    {
        var json = MinimalV2.Replace("\"schema\":2", "\"schema\":1", StringComparison.Ordinal);

        var exception = Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(json));

        Assert.Contains("schemat 1", exception.Message, StringComparison.Ordinal);
        Assert.Contains("wpf-app", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Schema3_RejectedAsNewer()
    {
        var json = MinimalV2.Replace("\"schema\":2", "\"schema\":3", StringComparison.Ordinal);

        var exception = Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(json));

        Assert.Contains("nowszej wersji", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Oversize_Rejected()
    {
        var json = new string(' ', ConfigurationFile.MaxBytes + 1);

        var exception = Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(json));

        Assert.Contains("za duży", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingField_NamesIt()
    {
        var json = """{"schema":2,"id":"t","boardKey":"xt","components":[]}""";

        var exception = Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(json));

        Assert.Contains("name", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_IsAtomic()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wpfapp4-config-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "machine.json");
        try
        {
            ConfigurationFile.Write(path, ConfigurationFile.Parse(MinimalV2));
            ConfigurationFile.Write(path, ConfigurationFile.Parse(MinimalV2.Replace("\"name\":\"T\"", "\"name\":\"Second\"", StringComparison.Ordinal)));

            Assert.False(File.Exists(path + ".tmp"));
            Assert.Equal("Second", ConfigurationFile.Parse(File.ReadAllText(path)).Name);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static string Config(string components = "[]", string extra = "") =>
        "{\"schema\":2,\"id\":\"t\",\"name\":\"T\",\"boardKey\":\"xt\",\"components\":" + components + extra + "}";

    private static string Nested(int depth) => Config(extra: ",\"parameters\":" + string.Concat(Enumerable.Repeat("[", depth)) + string.Concat(Enumerable.Repeat("]", depth)));

    private static string WithAttachment(string key, string value) =>
        Config("[{\"componentId\":\"fdc\",\"attachments\":{\"driveA\":{\"attachmentId\":\"floppy\",\"settings\":{\"" + key + "\":\"" + value + "\"}}}}]");

    private static string TempFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), "wpfapp4-cfgfile-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Read_TooBigFile_RefusedBeforeReading()
    {
        var path = TempFile("");
        try
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
                stream.SetLength(ConfigurationFile.MaxBytes + 1);

            // Opened without sharing: the size check must come from FileInfo, a read attempt would fail with another message.
            using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            var exception = Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Read(path));

            Assert.Contains("za duży", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Read_ValidFileWithBom_Loads()
    {
        var path = TempFile("\uFEFF" + MinimalV2);
        try
        {
            Assert.Equal("t", ConfigurationFile.Read(path).Id);
            Assert.Equal("t", ConfigurationFile.Parse("\uFEFF" + MinimalV2).Id);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData("NUL")]
    [InlineData("con.json")]
    [InlineData("COM1")]
    public void Read_DeviceNames_Refused(string name)
    {
        var exception = Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Read(name));

        Assert.Contains("urządzenia", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_MissingFile_IsConfigurationFileException() =>
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Read(Path.Combine(Path.GetTempPath(), "wpfapp4-nope-" + Guid.NewGuid().ToString("N") + ".json")));

    [Fact]
    public void Read_LockedFile_IsConfigurationFileException()
    {
        var path = TempFile(MinimalV2);
        try
        {
            using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Write_ReadOnlyTarget_IsConfigurationFileException_AndLeavesNoTemporaryFile()
    {
        var path = TempFile(MinimalV2);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Write(path, new MachineConfiguration("t", "T", "xt", [])));
            Assert.False(File.Exists(path + ".tmp"));
            Assert.Equal(MinimalV2, File.ReadAllText(path));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
    }

    [Fact]
    public void Depth16_Loads_Depth17_Refused()
    {
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Nested(17)));
        // Depth 15 arrays + the object and "parameters" property still fit in 16 levels but are not a string map: refused as corrupt too, never a crash.
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Nested(15)));
    }

    [Fact]
    public void Cards_32Allowed_33Refused()
    {
        string Cards(int count) => "[" + string.Join(",", Enumerable.Range(0, count).Select(_ => "{\"componentId\":\"cga\"}")) + "]";

        Assert.Equal(32, ConfigurationFile.Parse(Config(Cards(32))).Components.Count);
        Assert.Contains("kart", Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config(Cards(33)))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParametersAndSettings_64Allowed_65Refused()
    {
        string Map(int count) => "{" + string.Join(",", Enumerable.Range(0, count).Select(i => $"\"k{i}\":\"v\"")) + "}";

        Assert.Equal(64, ConfigurationFile.Parse(Config(extra: ",\"parameters\":" + Map(64))).Parameters!.Count);
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config(extra: ",\"parameters\":" + Map(65))));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config("[{\"componentId\":\"sb\",\"settings\":" + Map(65) + "}]")));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(WithAttachment("image", "a").Replace("\"settings\":{\"image\":\"a\"}", "\"settings\":" + Map(65), StringComparison.Ordinal)));
    }

    [Fact]
    public void IdentifierLength_64Allowed_65Refused()
    {
        Assert.Equal(64, ConfigurationFile.Parse(MinimalV2.Replace("\"t\"", "\"" + new string('a', 64) + "\"", StringComparison.Ordinal).Replace("\"name\":\"" + new string('a', 64) + "\"", "\"name\":\"T\"", StringComparison.Ordinal)).Id.Length);
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config().Replace("\"id\":\"t\"", "\"id\":\"" + new string('a', 65) + "\"", StringComparison.Ordinal)));
    }

    [Fact]
    public void PathLength_260Allowed_261Refused()
    {
        Assert.NotNull(ConfigurationFile.Parse(WithAttachment("image", new string('a', 260))));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(WithAttachment("image", new string('a', 261))));
    }

    [Theory]
    [InlineData("image", @"..\\..\\Windows\\x")]
    [InlineData("image", "a/../../x")]
    [InlineData("image", @"C:\\x")]
    [InlineData("image", "C:x")]
    [InlineData("path", @"\\\\server\\share\\x")]
    [InlineData("output", "/etc/x")]
    [InlineData("host", @"\\x")]
    public void AttachmentPaths_AbsoluteOrParent_Refused(string key, string value) =>
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(WithAttachment(key, value)));

    [Fact]
    public void AttachmentPaths_RelativeInsideFolder_Allowed()
    {
        Assert.NotNull(ConfigurationFile.Parse(WithAttachment("image", "ibm-pc-5150/disk.img")));
        Assert.NotNull(ConfigurationFile.Parse(WithAttachment("host", "localhost:23")));
    }

    [Fact]
    public void ImageFields_AbsoluteOrParent_Refused()
    {
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config(extra: ",\"hardDiskImage\":\"C:\\\\x\"")));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config(extra: ",\"floppyAImage\":\"..\\\\x\"")));
    }

    [Fact]
    public void BiosParameter_ParentOrAbsolute_RefusedInFile()
    {
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config(extra: ",\"parameters\":{\"bios\":\"..\\\\x\"}")));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config(extra: ",\"parameters\":{\"bios\":\"C:\\\\x\"}")));
        Assert.Equal("ibm/bios.rom", ConfigurationFile.Parse(Config(extra: ",\"parameters\":{\"bios\":\"ibm/bios.rom\"}")).Parameter("bios"));
    }

    [Fact]
    public void ResolveBios_StaysInsideRoms()
    {
        var roms = Path.Combine(Path.GetTempPath(), "wpfapp4-roms-" + Guid.NewGuid().ToString("N"));

        Assert.Equal(Path.Combine(roms, "ibm", "bios.rom"), ConfigurationFile.ResolveBios(roms, "ibm/bios.rom"));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.ResolveBios(roms, @"..\\x"));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.ResolveBios(roms, @"..\\..\\Windows\\x"));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.ResolveBios(roms, @"C:\\Windows\\x"));
        // A sibling directory with the same prefix is outside roms.
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.ResolveBios(roms, @"..\\" + Path.GetFileName(roms) + "-evil\\x"));
    }

    [Theory]
    [InlineData("ABC")]
    [InlineData("a b")]
    [InlineData("a_b")]
    [InlineData("a\n")]
    public void Identifiers_UppercaseSpaceOrOtherChars_Refused(string id)
    {
        Assert.False(ConfigurationFile.IsValidIdentifier(id));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(MinimalV2.Replace("\"id\":\"t\"", $"\"id\":\"{id}\"", StringComparison.Ordinal)));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(MinimalV2.Replace("\"boardKey\":\"xt\"", $"\"boardKey\":\"{id}\"", StringComparison.Ordinal)));
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse(Config("[{\"componentId\":\"" + id + "\"}]")));
    }

    [Fact]
    public void DuplicateIdKeys_Refused() =>
        Assert.Throws<ConfigurationFileException>(() => ConfigurationFile.Parse("""{"schema":2,"id":"a","id":"b","name":"T","boardKey":"xt","components":[]}"""));
}
