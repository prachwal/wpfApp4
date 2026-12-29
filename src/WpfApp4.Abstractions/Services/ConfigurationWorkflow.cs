using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Services;

/// <summary>
/// What every user of a machine configuration does with it: store it (after the file's own checks), apply it (a reset), load a preset, profile
/// or file, save to the library, export. One implementation for MCP (<c>machine_configure</c>) and the designer page, so there is no second path.
/// Failures are <see cref="ArgumentException"/> (bad input) or <see cref="InvalidOperationException"/> (the machine or the library refuses).
/// </summary>
public static class ConfigurationWorkflow
{
    /// <summary>A card's name in the user's language; the original product name or the code when no text exists.</summary>
    public static string CardName(ComponentDescriptor card, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(text);
        return text(card.Caption) is { } translated && translated != card.Caption ? translated : card.OriginalName ?? card.Code;
    }

    /// <summary>Names a coprocessor for the processor fitted to this board.</summary>
    public static string CardName(ComponentDescriptor card, Func<string, string> text, MachineConfiguration configuration, BoardSpec? board)
    {
        string name = CardName(card, text);
        if (card.Category != ComponentCategory.Coprocessor)
        {
            return name;
        }

        string? cpu = configuration.Parameter("cpu", board?.ParameterList.FirstOrDefault(parameter => parameter.Key == "cpu")?.Default);
        return cpu is not null
            ? $"{name} ({CoprocessorNaming.Name(card, cpu).Code})"
            : name;
    }

    /// <summary>The issue as the user reads it: <c>ConfigIssue_&lt;code&gt;</c> from the resources, with card, device and board names for the ids in its args.</summary>
    public static string IssueMessage(ConfigurationCatalog catalog, ConfigurationIssue issue, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(text);
        string key = "ConfigIssue_" + issue.Code;
        string template = text(key);
        if (template == key)
        {
            return $"{issue.Code}: {string.Join(", ", issue.Args)}";
        }

        // Some codes carry two argument shapes (bus-mismatch), so missing positions are blank rather than an error.
        object[] args = [.. issue.Args.Select(arg => (object)NameOf(catalog, arg, text)), "", "", "", ""];
        return string.Format(CultureInfo.CurrentCulture, template, args);
    }

    /// <summary>Name of a card, device or board for an id; the id itself when it is none of them.</summary>
    public static string NameOf(ConfigurationCatalog catalog, string id, Func<string, string> text) =>
        catalog.Component(id) is { } card ? CardName(card, text)
        : catalog.Attachment(id) is { } device ? text(device.Caption)
        : catalog.Board(id)?.DisplayName ?? id;

    /// <summary>An I/O or memory range as "0x3F8-0x3FF" (a single address without the dash).</summary>
    public static string Range(int start, int end) => start == end ? Hex(start) : $"{Hex(start)}-{Hex(end)}";

    /// <summary>Stores a configuration after the file's own checks (limits, ids, paths): an edit cannot get past what a file could not.</summary>
    public static void Store(IEmulatorConfigurationController controller, MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(configuration);
        MachineConfiguration checkedConfiguration = Parse(JsonNode.Parse(ConfigurationFile.Serialize(configuration))!);
        if (!controller.SetConfiguration(checkedConfiguration))
        {
            throw new ArgumentException($"Board '{configuration.BoardKey}' is not one of: {string.Join(", ", controller.Catalog.Boards.Select(board => board.Key))}.");
        }
    }

    /// <summary>Applies an edit: stores its result, or throws with the edit's error code.</summary>
    public static void Edit(IEmulatorConfigurationController controller, EditResult edit, string action)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (!edit.Ok)
        {
            throw new ArgumentException($"Cannot {action}: {edit.Error}{(edit.Detail is null ? string.Empty : $" ({edit.Detail})")}.");
        }

        Store(controller, edit.Configuration!);
    }

    /// <summary>Parses configuration JSON (an object or a string holding it) through <see cref="ConfigurationFile"/>.</summary>
    public static MachineConfiguration Parse(JsonNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        try
        {
            return ConfigurationFile.Parse(node is JsonValue value && value.TryGetValue(out string? json) ? json : node.ToJsonString());
        }
        catch (ConfigurationFileException exception)
        {
            throw new ArgumentException(exception.Message, exception);
        }
    }

    /// <summary>
    /// Resets the machine so that it is built from the stored configuration. Validator errors refuse it before the reset; a refusal by the
    /// machine itself (<see cref="IEmulatorConfigurationController.ConfigurationRefusal"/>) is thrown as the user's text. Returns a note when
    /// the machine is powered off (the configuration is used at the next power-on), else null.
    /// </summary>
    public static string? Apply(IEmulatorRuntimeController machine, IEmulatorConfigurationController controller, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(text);
        ConfigurationCatalog catalog = controller.Catalog;
        MachineConfiguration configuration = controller.Configuration;
        List<string> errors = [.. new ConfigurationValidator(catalog).Validate(configuration).Issues
            .Where(issue => issue.Severity == ConfigurationIssueSeverity.Error)
            .Select(issue => IssueMessage(catalog, issue, text).TrimEnd('.'))];
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Configuration '{configuration.Id}' has errors: {string.Join("; ", errors.Take(3))}{(errors.Count > 3 ? $"; and {errors.Count - 3} more" : string.Empty)}. Fix them with machine_configure or revert.");
        }

        if (!machine.Reset())
        {
            return "The machine is powered off: the configuration is used at the next power-on.";
        }

        // The machine checks the configuration again when it is built; a refused start leaves the running machine as it was.
        return controller.ConfigurationRefusal is { } refusal ? throw new InvalidOperationException(refusal) : null;
    }

    /// <summary>Stores what the running machine was built from again.</summary>
    public static void Revert(IEmulatorConfigurationController controller) =>
        Store(controller, controller.ActiveConfiguration ?? throw new InvalidOperationException("The machine has not been built yet; there is nothing to revert to."));

    /// <summary>A built-in preset or library profile by id (an override or library profile first), else a preset of the catalog.</summary>
    public static MachineConfiguration LoadPreset(ConfigurationCatalog catalog, ConfigurationStore? store, string presetId)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return store?.ResolveForCatalog(catalog).FirstOrDefault(item => string.Equals(item.Configuration.Id, presetId, StringComparison.OrdinalIgnoreCase))?.Configuration
            ?? store?.Find(presetId)
            ?? catalog.Presets.FirstOrDefault(item => string.Equals(item.Id, presetId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Parameter 'presetId' must be one of: {string.Join(", ", catalog.Presets.Select(item => item.Id).Concat(store?.All.Where(item => !item.BuiltIn).Select(item => item.Id) ?? []))}.");
    }

    /// <summary>Reads an absolute .json file as untrusted data (size before reading, limits, no absolute or '..' paths inside).</summary>
    public static MachineConfiguration LoadFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !Path.IsPathFullyQualified(filePath) || !filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Parameter 'filePath' must be the absolute path of a .json file.");
        }

        try
        {
            return ConfigurationFile.Read(filePath);
        }
        catch (ConfigurationFileException exception)
        {
            throw new ArgumentException(exception.Message, exception);
        }
    }

    /// <summary>Writes the configuration to the library (never anywhere else) and returns it under its id; <paramref name="filePath"/> must be inside the library; <paramref name="asNew"/> gives it a new id made from the name (the designer's "save as").</summary>
    public static MachineConfiguration SaveToLibrary(IEmulatorConfigurationController controller, ConfigurationStore? store, string? name, string? filePath = null, bool asNew = false)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ConfigurationStore library = store ?? throw new InvalidOperationException("The configuration library is not available.");
        MachineConfiguration configuration = controller.Configuration;
        string? id;
        if (filePath is not null)
        {
            string full = Path.GetFullPath(filePath);
            if (!string.Equals(Path.GetDirectoryName(full), library.LibraryDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetExtension(full), ".json", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Parameter 'filePath' must be a .json file directly inside the library directory '{library.LibraryDirectory}'.");
            }

            id = Path.GetFileNameWithoutExtension(full);
        }
        else
        {
            // Save under the current id (allowing overrides for built-in presets); asNew creates a fresh custom id.
            id = asNew ? library.NewId(name ?? configuration.Name) : configuration.Id;
        }

        if (!ConfigurationFile.IsValidIdentifier(id))
        {
            throw new ArgumentException($"'{id}' is not a valid profile id: use lower-case letters, digits and '-'.");
        }

        MachineConfiguration saved = configuration with { Id = id, Name = name ?? configuration.Name, BuiltIn = false };
        try
        {
            library.SaveUserProfile(saved);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ConfigurationFileException or IOException)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }

        return saved;
    }

    /// <summary>Clones the current configuration under a new custom id and saves it to the library.</summary>
    public static MachineConfiguration CloneInLibrary(IEmulatorConfigurationController controller, ConfigurationStore? store, string? name = null) =>
        SaveToLibrary(controller, store, name, filePath: null, asNew: true);

    /// <summary>Removes any user override for a built-in preset and returns the clean built-in template.</summary>
    public static MachineConfiguration ResetToBuiltIn(ConfigurationCatalog catalog, ConfigurationStore? store, string presetId)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        MachineConfiguration preset = catalog.Presets.FirstOrDefault(item => string.Equals(item.Id, presetId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"'{presetId}' is not a built-in preset.", nameof(presetId));
        _ = store?.ResetOverride(preset.Id);
        return preset;
    }

    /// <summary>Deletes a library profile; a built-in preset is refused.</summary>
    public static void DeleteFromLibrary(ConfigurationStore? store, string id)
    {
        ConfigurationStore library = store ?? throw new InvalidOperationException("The configuration library is not available (no machine module with configurations is loaded).");
        MachineConfiguration found = library.Find(id) ?? throw new ArgumentException($"'{id}' is not in the library.");
        if (found.BuiltIn)
        {
            throw new ArgumentException($"'{id}' is a built-in preset and cannot be deleted.");
        }

        library.Delete(found.Id);
    }

    /// <summary>Writes the configuration as a .json file the user chose (designer only: MCP never writes outside the library).</summary>
    public static void Export(MachineConfiguration configuration, string filePath)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!Path.IsPathFullyQualified(filePath))
        {
            throw new ArgumentException("The export path must be absolute.", nameof(filePath));
        }

        try
        {
            ConfigurationFile.Write(filePath, configuration with { BuiltIn = false });
        }
        catch (Exception exception) when (exception is ConfigurationFileException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }
    }

    private static string Hex(int value) => "0x" + value.ToString("X", CultureInfo.InvariantCulture);
}
