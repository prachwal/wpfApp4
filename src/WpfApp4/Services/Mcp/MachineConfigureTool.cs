using System.IO;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Services.Mcp;

/// <summary>
/// The <c>machine_configure</c> MCP tool: the board, cards, jumpers and devices of a machine built from a configuration (PC family), and the
/// library of saved profiles. The configuration is stored at once but the machine takes it only at its next power-on or reset
/// (<c>apply</c> does that reset); a configuration with errors is stored too, so it can be corrected step by step. Files are untrusted data:
/// they go through <see cref="ConfigurationFile"/> (size, depth, ids, no absolute or <c>..</c> paths) and are never written outside the library.
/// </summary>
public static class MachineConfigureTool
{
    public const string Name = "machine_configure";

    public static readonly string[] Actions =
        ["get", "set", "apply", "revert", "load", "save", "list", "delete", "place", "remove", "jumper", "attach", "detach", "board", "parameter"];

    /// <summary>Actions that only look: they never add a machine to the start page.</summary>
    public static bool IsReadOnly(string action) => action is "get" or "save" or "list" or "delete";

    /// <summary>Actions of the library; they need no machine.</summary>
    public static bool IsLibraryOnly(string action) => action is "list" or "delete";

    private static readonly HashSet<string> NetworkDevices =
        new(["serial-host", "net-slirp", "net-hub"], StringComparer.Ordinal);

    public static JsonObject Schema(IEnumerable<ConfigurationCatalog> catalogs)
    {
        string overview = string.Join("; ", catalogs.Select(catalog =>
            $"{catalog.MachineId}: boards {string.Join(", ", catalog.Boards.Select(board => board.Key))}; "
            + $"cards {string.Join(", ", catalog.Components.Select(card => card.Id))}; "
            + $"devices {string.Join(", ", catalog.Attachments.Select(device => device.Id))}; "
            + $"presets {string.Join(", ", catalog.Presets.Select(preset => preset.Id))}"));
        return new JsonObject
        {
            ["name"] = Name,
            ["description"] = "The board, cards in slots, jumpers and devices on the card connectors of a machine built from a configuration (IBM PC: XT, AT and PS/2 boards); 8-bit machines: use set_expansion. "
                + "'get' returns the saved configuration, cards (slot, jumpers, resources as hex ranges, connectors), freeSlots, valid, issues (code and message in the UI language), resetPending (a running machine was built from another configuration) and, with includeCatalog, what can be put on the board. "
                + "'set' replaces the whole configuration (configuration: the JSON of 'get', schema 2); one with errors is stored too, so it can be corrected. 'place', 'remove', 'jumper', 'attach' and 'detach' change one thing (componentId, optional slotId, key/value, pointId, attachmentId, settings); 'board' sets ramKb and/or clockHz (one of the board's options) and 'parameter' sets a board parameter (key such as cpu, value one of its options). "
                + "Nothing resets the machine except 'apply' (and set_expansion): the machine is built from the saved configuration at its next power-on or reset; 'apply' resets it now and is refused, with the reason, when the configuration has errors or asks for something the machine cannot do yet. 'revert' returns to what the running machine was built from. "
                + "'load' takes presetId (a built-in preset or a library profile) or filePath (an absolute .json file; size, ids and paths are checked, no path may be absolute or contain '..'). 'save' stores the configuration in the profile library (name, optional filePath inside the library directory): the same name as the current configuration overwrites its profile, another name creates a NEW profile (new id from the name) and the old one stays; 'list' and 'delete' (configId) work on the library. "
                + "Serial-host and network devices are stored only: connections open when the user consents in the machine's panel, never from here. " + overview + ".",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["machineId"] = new JsonObject { ["type"] = "string", ["description"] = "A machine with a configuration, 'pc' or an instance such as 'pc-2' (see 'machines' in app_get_state). A type that is not on the start page is added by an action that changes something; get, save, list and delete are refused for it." },
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = ToJsonArray(Actions), ["default"] = "get" },
                    ["configuration"] = new JsonObject { ["type"] = "object", ["description"] = "set: the whole configuration (id, name, boardKey, components, optional ramKb, clockHz, parameters, schema 2)." },
                    ["presetId"] = new JsonObject { ["type"] = "string", ["description"] = "load: id of a built-in preset or a library profile." },
                    ["filePath"] = new JsonObject { ["type"] = "string", ["description"] = "load: absolute path of a .json configuration file. save: optional path inside the library directory; the file name without .json is the profile id." },
                    ["name"] = new JsonObject { ["type"] = "string", ["description"] = "save: the profile's name (default: the configuration's name). A name different from the current configuration's creates a new profile; the old one is kept." },
                    ["configId"] = new JsonObject { ["type"] = "string", ["description"] = "delete: id of a library profile (a built-in preset cannot be deleted)." },
                    ["includeCatalog"] = new JsonObject { ["type"] = "boolean", ["description"] = "get: also return the catalog (boards, presets, cards that fit the board with jumper options and connector devices)." },
                    ["componentId"] = new JsonObject { ["type"] = "string", ["description"] = "place, remove, jumper, attach, detach: a card id." },
                    ["slotId"] = new JsonObject { ["type"] = "string", ["description"] = "place: the slot (default: the first free one that fits). remove, jumper, attach, detach: which card when two are fitted." },
                    ["key"] = new JsonObject { ["type"] = "string", ["description"] = "jumper: the jumper's key. parameter: the board parameter's key." },
                    ["ramKb"] = new JsonObject { ["type"] = "integer", ["description"] = "board: RAM in KB, one of the board's options." },
                    ["clockHz"] = new JsonObject { ["type"] = "integer", ["description"] = "board: CPU clock in Hz, one of the board's options." },
                    ["value"] = new JsonObject { ["type"] = "string", ["description"] = "jumper: one of the jumper's options, such as '0x3F8'. parameter: one of the parameter's options." },
                    ["pointId"] = new JsonObject { ["type"] = "string", ["description"] = "attach, detach: the connector's id." },
                    ["attachmentId"] = new JsonObject { ["type"] = "string", ["description"] = "attach: the device's id (replaces what is on the connector)." },
                    ["settings"] = new JsonObject { ["type"] = "object", ["additionalProperties"] = new JsonObject { ["type"] = "string" }, ["description"] = "place: jumper settings; attach: device settings such as image (a relative file name)." },
                },
            },
        };
    }

    /// <summary>list and delete: the library of profiles.</summary>
    public static object Library(ConfigurationStore? store, string action, JsonObject args)
    {
        ConfigurationStore library = store ?? throw new InvalidOperationException("The configuration library is not available (no machine module with configurations is loaded).");
        if (action == "delete")
        {
            ConfigurationWorkflow.DeleteFromLibrary(store, Text(args, "configId") ?? throw new ArgumentException("Parameter 'configId' is required for delete."));
        }

        return new
        {
            success = true,
            action,
            directory = library.LibraryDirectory,
            presets = library.All.Where(item => item.BuiltIn).Select(Describe),
            library = library.All.Where(item => !item.BuiltIn).Select(Describe),
        };
    }

    /// <summary>Every other action, on one machine.</summary>
    public static JsonObject Handle(IEmulatorRuntimeController machine, IEmulatorConfigurationController controller, string? instanceId, ConfigurationStore? store,
        string action, JsonObject args, Func<string, string> text)
    {
        ConfigurationCatalog catalog = controller.Catalog;
        bool includeCatalog = args["includeCatalog"] is JsonValue flag && flag.TryGetValue(out bool wanted) && wanted;
        string? note = null;
        bool changed = true;

        switch (action)
        {
            case "get":
                changed = false;
                break;
            case "set":
                ConfigurationWorkflow.Store(controller, ConfigurationWorkflow.Parse(args["configuration"] ?? throw new ArgumentException("Parameter 'configuration' is required for set.")));
                break;
            case "revert":
                ConfigurationWorkflow.Revert(controller);
                break;
            case "load":
                ConfigurationWorkflow.Store(controller, Load(catalog, store, args));
                break;
            case "save":
                changed = false;
                // Like "save as new" in the designer: another name than the current one makes a new profile and the old one stays.
                string? saveName = Text(args, "name");
                ConfigurationWorkflow.Store(controller, ConfigurationWorkflow.SaveToLibrary(controller, store, saveName, Text(args, "filePath"),
                    asNew: saveName is not null && saveName != controller.Configuration.Name));
                break;
            case "apply":
                note = ConfigurationWorkflow.Apply(machine, controller, text);
                break;
            case "place":
                ConfigurationWorkflow.Edit(controller, ConfigurationEdits.Place(catalog, controller.Configuration, Required(args, "componentId"), Text(args, "slotId"), Settings(args)), action);
                break;
            case "remove":
                ConfigurationWorkflow.Edit(controller, ConfigurationEdits.Remove(catalog, controller.Configuration, Required(args, "componentId"), Text(args, "slotId")), action);
                break;
            case "jumper":
                ConfigurationWorkflow.Edit(controller, ConfigurationEdits.SetJumper(catalog, controller.Configuration, Required(args, "componentId"), Text(args, "slotId"), Required(args, "key"), Required(args, "value")), action);
                break;
            case "attach":
                ConfigurationWorkflow.Edit(controller, ConfigurationEdits.Attach(catalog, controller.Configuration, Required(args, "componentId"), Text(args, "slotId"), Required(args, "pointId"), Required(args, "attachmentId"), Settings(args)), action);
                break;
            case "detach":
                ConfigurationWorkflow.Edit(controller, ConfigurationEdits.Detach(controller.Configuration, Required(args, "componentId"), Text(args, "slotId"), Required(args, "pointId")), action);
                break;
            case "board":
                ConfigurationWorkflow.Edit(controller, ConfigurationEdits.SetBoard(catalog, controller.Configuration, Number<int>(args, "ramKb"), Number<long>(args, "clockHz")), action);
                break;
            case "parameter":
                ConfigurationWorkflow.Edit(controller, ConfigurationEdits.SetParameter(catalog, controller.Configuration, Required(args, "key"), Required(args, "value")), action);
                break;
            default:
                throw new ArgumentException($"Unsupported machine_configure action '{action}'. Actions: {string.Join(", ", Actions)}.");
        }

        JsonObject result = ConfigurationPayload.Build(catalog, controller.Configuration, controller.ActiveConfiguration, text, includeCatalog, controller.ConfigurationRefusal);
        result["success"] = true;
        result["action"] = action;
        result["instanceId"] = instanceId;
        result["changed"] = changed;
        result["note"] = note;
        // Nothing here opens a connection: a file may name a serial host or a network, and only the user's consent in the panel connects.
        if (controller.Configuration.Components.Any(item => item.Attachments?.Values.Any(device => NetworkDevices.Contains(device.AttachmentId)) == true))
        {
            result["networkConsent"] = "Serial-host and network devices are stored only; connections open when the user consents in the machine's panel.";
        }

        return result;
    }

    private static MachineConfiguration Load(ConfigurationCatalog catalog, ConfigurationStore? store, JsonObject args) =>
        Text(args, "presetId") is { } presetId ? ConfigurationWorkflow.LoadPreset(catalog, store, presetId)
        : Text(args, "filePath") is { } filePath ? ConfigurationWorkflow.LoadFile(filePath)
        : throw new ArgumentException("Parameter 'presetId' or 'filePath' is required for load.");

    private static object Describe(MachineConfiguration item) => new { id = item.Id, name = item.Name, board = item.BoardKey, builtIn = item.BuiltIn };

    private static string? Text(JsonObject args, string name) => args[name] is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static T? Number<T>(JsonObject args, string name) where T : struct =>
        args[name] is JsonValue value && value.TryGetValue(out T number) ? number : null;

    private static string Required(JsonObject args, string name) => Text(args, name) ?? throw new ArgumentException($"Parameter '{name}' is required.");

    private static Dictionary<string, string>? Settings(JsonObject args)
    {
        if (args["settings"] is not JsonObject settings)
        {
            return null;
        }

        return settings.ToDictionary(pair => pair.Key, pair => pair.Value is JsonValue value && value.TryGetValue(out string? text) ? text
            : pair.Value?.ToJsonString().Trim('"') ?? string.Empty);
    }

    private static JsonArray ToJsonArray(IEnumerable<string> values) => [.. values.Select(value => (JsonNode?)JsonValue.Create(value))];
}
