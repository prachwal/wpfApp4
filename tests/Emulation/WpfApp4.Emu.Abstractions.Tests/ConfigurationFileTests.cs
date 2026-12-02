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
}
