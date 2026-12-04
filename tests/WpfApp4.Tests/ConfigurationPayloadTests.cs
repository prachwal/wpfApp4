using System.Globalization;
using System.Resources;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Services;
using WpfApp4.Services.Mcp;
using Xunit;

namespace WpfApp4.Tests;

public sealed class ConfigurationPayloadTests
{
    private static readonly ConfigurationCatalog Catalog = new(
        "fake",
        [new("xt", "Test XT", [new("slot1", SlotBus.Isa8, "Slot 1"), new("slot2", SlotBus.Isa8, "Slot 2")], [64], 64, [4_770_000], 4_770_000)],
        [
            new("serial", ComponentCategory.Serial, "COM", "Pc_Card_Serial", "Pc_Card_Serial_Desc", SlotBus.Isa8, null, ["xt"], [],
                Resources: new(Memory: [new(0xC8000, 0xC9FFF)]),
                Jumpers: [new("port", "Pc_Jumper_Address", [new("0x3F8", "COM1", new(Io: [new(0x3F8, 0x3FF)], Irq: 4, Dma: 1))], "0x3F8")],
                OriginalName: "COM card", MaxInstances: 2),
        ],
        [],
        []);

    private static string English(string key) => key switch
    {
        "ConfigIssue_io-overlap" => "{0} and {1} use the same I/O ports.",
        "Pc_Card_Serial" => "Serial card",
        _ => key,
    };

    [Fact]
    public void Resources_AreHexRanges()
    {
        MachineConfiguration configuration = new("c", "C", "xt", [new("serial", "slot1")]);

        JsonObject payload = ConfigurationPayload.Build(Catalog, configuration, null, English);

        JsonObject resources = payload["cards"]![0]!["resources"]!.AsObject();
        Assert.Equal("0x3F8-0x3FF", resources["io"]![0]!.GetValue<string>());
        Assert.Equal("0xC8000-0xC9FFF", resources["memory"]![0]!.GetValue<string>());
        Assert.Equal(4, resources["irq"]![0]!.GetValue<int>());
        Assert.Equal(1, resources["dma"]![0]!.GetValue<int>());
        Assert.Equal("slot2", payload["freeSlots"]![0]!["slot"]!.GetValue<string>());
        Assert.Equal("Serial card", payload["cards"]![0]!["name"]!.GetValue<string>());
    }

    [Fact]
    public void Issues_UseTheTextOfTheUiLanguage_AndNameTheCards()
    {
        MachineConfiguration clash = new("c", "C", "xt", [new("serial", "slot1"), new("serial", "slot2")]);

        JsonObject payload = ConfigurationPayload.Build(Catalog, clash, null, English);

        JsonObject issue = payload["issues"]!.AsArray().Select(item => item!.AsObject()).First(item => item["code"]!.GetValue<string>() == "io-overlap");
        Assert.Equal("Serial card and Serial card use the same I/O ports.", issue["message"]!.GetValue<string>());
        Assert.Equal("error", issue["severity"]!.GetValue<string>());
        Assert.Equal("slot2", issue["slot"]!.GetValue<string>());
        Assert.False(payload["valid"]!.GetValue<bool>());
    }

    [Fact]
    public void AnIssueWithoutText_FallsBackToItsCode_AndResetPendingComparesTheConfigurations()
    {
        MachineConfiguration configuration = new("c", "C", "nope", []);
        MachineConfiguration other = configuration with { Name = "Other" };

        JsonObject payload = ConfigurationPayload.Build(Catalog, configuration, other, key => key);

        Assert.StartsWith("unknown-board:", payload["issues"]![0]!["message"]!.GetValue<string>());
        Assert.True(payload["resetPending"]!.GetValue<bool>());
        Assert.False(ConfigurationPayload.Build(Catalog, configuration, configuration, key => key)["resetPending"]!.GetValue<bool>());
    }

    [Fact]
    public void EveryIssueCodeTheValidatorCanRaise_HasATextInBothLanguages()
    {
        string[] codes =
        [
            "unknown-board", "unknown-component", "unknown-slot", "no-slot", "slot-occupied", "bus-mismatch", "board-mismatch", "exclusive-group", "requires",
            "duplicate-component", "instance-limit", "jumper-value", "bad-setting", "io-overlap", "irq-conflict", "dma-conflict", "memory-overlap",
            "attachment-point", "attachment-unknown", "attachment-kind", "attachment-card", "parameter-unknown", "parameter-value", "ram-value", "planar-required",
            "romset-unknown", "romset-missing",
        ];
        string[] keys = [.. codes.Select(code => "ConfigIssue_" + code), "Pc_Unavailable_NoFreeSlot", "Pc_Unavailable_Board", "Pc_Unavailable_BuiltIn", "Pc_Unavailable_Requires", "Pc_Unavailable_Conflict"];
        ResourceManager manager = new("WpfApp4.Resources.Strings", typeof(LocalizationService).Assembly);

        foreach (string key in keys)
        {
            Assert.False(string.IsNullOrEmpty(manager.GetString(key, CultureInfo.GetCultureInfo("en-US"))), $"{key} (en)");
            Assert.False(string.IsNullOrEmpty(manager.GetString(key, CultureInfo.GetCultureInfo("pl-PL"))), $"{key} (pl)");
        }
    }
}
