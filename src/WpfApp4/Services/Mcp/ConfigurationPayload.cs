using System.Globalization;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Services.Mcp;

/// <summary>
/// The answer of <c>machine_configure</c>: the configuration with its cards, slots, jumpers, resources as hex ranges, connectors and the
/// validator's issues in the user's language. Pure (no WPF, no files): <c>text</c> turns a resource key into text and returns the key itself
/// when there is none, as <see cref="ILocalizationService.GetString"/> does.
/// </summary>
public static class ConfigurationPayload
{
    public static JsonObject Build(ConfigurationCatalog catalog, MachineConfiguration configuration, MachineConfiguration? active,
        Func<string, string> text, bool includeCatalog = false, string? refusal = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(text);

        BoardSpec? board = catalog.Board(configuration.BoardKey);
        ConfigurationValidation validation = new ConfigurationValidator(catalog).Validate(configuration);
        string json = ConfigurationFile.Serialize(configuration);
        JsonArray issues = [.. validation.Issues.Select(issue => Issue(catalog, issue, text))];

        JsonObject payload = new()
        {
            ["machineId"] = catalog.MachineId,
            ["configuration"] = JsonNode.Parse(json),
            ["presetId"] = catalog.Presets.Any(preset => Same(preset.Id, configuration.Id)) ? configuration.Id : null,
            ["board"] = board is null ? null : Board(board, configuration, text),
            ["valid"] = validation.IsValid,
            ["running"] = active is not null,
            ["activeConfigurationId"] = active?.Id,
            // A running machine was built from another configuration; apply (a reset) or revert brings them together.
            ["resetPending"] = active is not null && ConfigurationFile.Serialize(active) != json,
            ["refusal"] = refusal,
            ["cards"] = board is null ? new JsonArray() : new JsonArray([.. configuration.Components.Select(placed => Card(catalog, placed, text))]),
            ["freeSlots"] = board is null ? new JsonArray() : FreeSlots(board, configuration),
            ["issues"] = issues,
        };
        if (includeCatalog)
        {
            payload["catalog"] = Catalog(catalog, board, text);
        }

        return payload;
    }

    /// <summary>The issue as the user reads it: <c>ConfigIssue_&lt;code&gt;</c> from the resources, with card, device and board names for the ids in <c>args</c>.</summary>
    public static JsonObject Issue(ConfigurationCatalog catalog, ConfigurationIssue issue, Func<string, string> text)
    {
        string key = "ConfigIssue_" + issue.Code;
        string template = text(key);
        string message;
        if (template == key)
        {
            message = $"{issue.Code}: {string.Join(", ", issue.Args)}";
        }
        else
        {
            // Some codes carry two argument shapes (bus-mismatch), so missing positions are blank rather than an error.
            object[] args = [.. issue.Args.Select(arg => (object)NameOf(catalog, arg, text)), "", "", "", ""];
            message = string.Format(CultureInfo.CurrentCulture, template, args);
        }

        return new JsonObject
        {
            ["severity"] = issue.Severity == ConfigurationIssueSeverity.Error ? "error" : "warning",
            ["code"] = issue.Code,
            ["message"] = message,
            ["slot"] = issue.SlotId,
            ["componentId"] = issue.ComponentId,
            ["parameter"] = issue.ParameterKey,
            ["args"] = new JsonArray([.. issue.Args.Select(arg => (JsonNode?)JsonValue.Create(arg))]),
        };
    }

    /// <summary>An I/O or memory range as "0x3F8-0x3FF" (a single address without the dash).</summary>
    public static string Range(int start, int end) => start == end ? Hex(start) : $"{Hex(start)}-{Hex(end)}";

    private static string Hex(int value) => "0x" + value.ToString("X", CultureInfo.InvariantCulture);

    private static JsonObject Board(BoardSpec board, MachineConfiguration configuration, Func<string, string> text) => new()
    {
        ["key"] = board.Key,
        ["name"] = board.DisplayName,
        ["ramKb"] = configuration.RamKb ?? board.DefaultRamKb,
        ["ramOptionsKb"] = new JsonArray([.. board.RamKb.Select(value => (JsonNode?)JsonValue.Create(value))]),
        ["clockHz"] = configuration.ClockHz ?? board.DefaultClockHz,
        ["clockOptionsHz"] = new JsonArray([.. board.ClocksHz.Select(value => (JsonNode?)JsonValue.Create(value))]),
        ["slots"] = new JsonArray([.. board.Slots.Select(slot => (JsonNode?)new JsonObject { ["id"] = slot.Id, ["bus"] = slot.Bus.ToString(), ["label"] = slot.Label })]),
        ["builtIn"] = new JsonArray([.. board.PlanarList.Select(id => (JsonNode?)JsonValue.Create(id))]),
        ["parameters"] = new JsonArray([.. board.ParameterList.Select(parameter => (JsonNode?)new JsonObject
        {
            ["key"] = parameter.Key,
            ["label"] = Label(text, parameter.Label),
            ["value"] = configuration.Parameter(parameter.Key, parameter.Default),
            ["options"] = new JsonArray([.. parameter.Options.Select(option => (JsonNode?)new JsonObject { ["value"] = option.Value, ["label"] = Label(text, option.Label) })]),
        })]),
    };

    private static JsonObject Card(ConfigurationCatalog catalog, PlacedComponent placed, Func<string, string> text)
    {
        ComponentDescriptor? card = catalog.Component(placed.ComponentId);
        JsonObject result = new()
        {
            ["slot"] = placed.SlotId,
            ["componentId"] = placed.ComponentId,
            ["name"] = card is null ? placed.ComponentId : CardName(card, text),
            ["bus"] = card?.RequiredBus?.ToString(),
        };
        if (card is null)
        {
            return result;
        }

        result["jumpers"] = new JsonArray([.. card.JumperList.Select(jumper => (JsonNode?)new JsonObject
        {
            ["key"] = jumper.Key,
            ["label"] = Label(text, jumper.Label),
            ["value"] = PlacedSettings.Chosen(jumper, placed.Settings).Value,
            ["default"] = jumper.Default,
            ["options"] = new JsonArray([.. jumper.Options.Select(option => (JsonNode?)new JsonObject { ["value"] = option.Value, ["label"] = option.Label })]),
        })]);
        result["resources"] = Resources(card, placed);
        result["connectors"] = new JsonArray([.. card.Points.Select(point =>
        {
            PlacedAttachment? attached = placed.Attachments is not null && placed.Attachments.TryGetValue(point.Id, out PlacedAttachment? found) ? found : null;
            return (JsonNode?)new JsonObject
            {
                ["id"] = point.Id,
                ["kind"] = point.Kind,
                ["label"] = point.Label,
                ["attached"] = attached is null ? null : new JsonObject
                {
                    ["attachmentId"] = attached.AttachmentId,
                    ["name"] = catalog.Attachment(attached.AttachmentId) is { } device ? Label(text, device.Caption) : attached.AttachmentId,
                    ["settings"] = attached.Settings is null ? null : JsonSerializerNode(attached.Settings),
                },
            };
        })]);
        return result;
    }

    /// <summary>Ports and memory as hex ranges, IRQ and DMA as numbers, from the card's fixed resources and its chosen jumper options.</summary>
    private static JsonObject Resources(ComponentDescriptor card, PlacedComponent placed)
    {
        List<ResourceClaim> claims = [.. PlacedSettings.Claims(card, placed)];
        return new JsonObject
        {
            ["io"] = new JsonArray([.. claims.Where(claim => claim.Kind == ResourceKind.PortRange).Select(claim => (JsonNode?)Range(claim.Start, claim.End))]),
            ["irq"] = new JsonArray([.. claims.Where(claim => claim.Kind == ResourceKind.Irq).Select(claim => (JsonNode?)JsonValue.Create(claim.Start))]),
            ["dma"] = new JsonArray([.. claims.Where(claim => claim.Kind == ResourceKind.Dma).Select(claim => (JsonNode?)JsonValue.Create(claim.Start))]),
            ["memory"] = new JsonArray([.. claims.Where(claim => claim.Kind == ResourceKind.Memory).Select(claim => (JsonNode?)Range(claim.Start, claim.End))]),
        };
    }

    private static JsonArray FreeSlots(BoardSpec board, MachineConfiguration configuration)
    {
        HashSet<string> taken = [.. configuration.Components.Where(item => item.SlotId is not null).Select(item => item.SlotId!)];
        return [.. board.Slots.Where(slot => !taken.Contains(slot.Id)).Select(slot => (JsonNode?)new JsonObject { ["slot"] = slot.Id, ["bus"] = slot.Bus.ToString(), ["label"] = slot.Label })];
    }

    /// <summary>What can be put on the board: boards and presets, then each compatible card with its jumper options and the devices its connectors take.</summary>
    private static JsonObject Catalog(ConfigurationCatalog catalog, BoardSpec? board, Func<string, string> text) => new()
    {
        ["boards"] = new JsonArray([.. catalog.Boards.Select(item => (JsonNode?)new JsonObject { ["key"] = item.Key, ["name"] = item.DisplayName })]),
        ["presets"] = new JsonArray([.. catalog.Presets.Select(item => (JsonNode?)new JsonObject { ["id"] = item.Id, ["name"] = item.Name, ["board"] = item.BoardKey })]),
        ["cards"] = new JsonArray([.. (board is null ? [] : catalog.CompatibleWith(board.Key)).Select(card => (JsonNode?)new JsonObject
        {
            ["id"] = card.Id,
            ["name"] = CardName(card, text),
            ["description"] = Label(text, card.Description),
            ["category"] = card.Category.ToString(),
            ["bus"] = card.RequiredBus?.ToString(),
            ["maxInstances"] = card.MaxInstances,
            ["exclusiveGroup"] = card.ExclusiveGroup,
            ["requires"] = new JsonArray([.. card.Requires.Select(id => (JsonNode?)JsonValue.Create(id))]),
            ["jumpers"] = new JsonArray([.. card.JumperList.Select(jumper => (JsonNode?)new JsonObject
            {
                ["key"] = jumper.Key,
                ["label"] = Label(text, jumper.Label),
                ["default"] = jumper.Default,
                ["options"] = new JsonArray([.. jumper.Options.Select(option => (JsonNode?)new JsonObject { ["value"] = option.Value, ["label"] = option.Label })]),
            })]),
            ["connectors"] = new JsonArray([.. card.Points.Select(point => (JsonNode?)new JsonObject
            {
                ["id"] = point.Id,
                ["kind"] = point.Kind,
                ["label"] = point.Label,
                ["devices"] = new JsonArray([.. catalog.CompatibleWith(card.Id, point.Id).Select(device => (JsonNode?)new JsonObject
                {
                    ["id"] = device.Id,
                    ["name"] = Label(text, device.Caption),
                    ["settings"] = new JsonArray([.. (device.SettingKeys ?? []).Select(key => (JsonNode?)JsonValue.Create(key))]),
                })]),
            })]),
        })]),
    };

    /// <summary>The card's name in the user's language; the original product name or the code when no text exists.</summary>
    public static string CardName(ComponentDescriptor card, Func<string, string> text) =>
        text(card.Caption) is { } translated && translated != card.Caption ? translated : card.OriginalName ?? card.Code;

    private static string Label(Func<string, string> text, string key) => text(key);

    private static string NameOf(ConfigurationCatalog catalog, string arg, Func<string, string> text) =>
        catalog.Component(arg) is { } card ? CardName(card, text)
        : catalog.Attachment(arg) is { } device ? text(device.Caption)
        : catalog.Board(arg)?.DisplayName ?? arg;

    private static JsonObject JsonSerializerNode(IReadOnlyDictionary<string, string> values) =>
        new JsonObject([.. values.Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)JsonValue.Create(pair.Value)))]);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
