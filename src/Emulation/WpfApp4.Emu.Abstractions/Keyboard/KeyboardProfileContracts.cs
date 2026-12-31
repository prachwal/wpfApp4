using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfApp4.Emu.Abstractions.Keyboard;

/// <summary>
/// Declarative keyboard profile (schemaVersion = 1) separating physical guest keys,
/// host-to-guest bindings, and text-to-sequence bindings from WPF/MCP/hardware code.
/// </summary>
public sealed record KeyboardProfile
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string MachineId { get; init; } = string.Empty;
    public string ProfileId { get; init; } = "physical-default";
    public string? DisplayName { get; init; }
    public string? Notes { get; init; }
    public KeyboardMatrixLayout? Matrix { get; init; }
    public IReadOnlyList<GuestKeyDefinition> GuestKeys { get; init; } = [];
    public IReadOnlyList<KeyboardBinding> Bindings { get; init; } = [];
    public IReadOnlyList<KeyboardTextBinding> TextBindings { get; init; } = [];
}

public sealed record KeyboardMatrixLayout(int Columns, int Rows, string? ActiveLevel = null);

public sealed record GuestKeyDefinition
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? ShiftedLabel { get; init; }
    public string Kind { get; init; } = "momentary";
    public GuestKeyHardware Hardware { get; init; } = new();
    public string? Source { get; init; }
    public string? Notes { get; init; }
}

public sealed record GuestKeyHardware
{
    /// <summary>One of: matrix, scancode, protocol, signal, gamepad.</summary>
    public string Kind { get; init; } = "matrix";
    public int? Column { get; init; }
    public int? Row { get; init; }
    public string? Code { get; init; }
    public string? Signal { get; init; }
}

public sealed record KeyboardBinding
{
    public string HostKey { get; init; } = string.Empty;
    public IReadOnlyList<string> Modifiers { get; init; } = [];
    public IReadOnlyList<string> GuestKeys { get; init; } = [];
    public bool IsAlias { get; init; }
    public string? Notes { get; init; }
}

public sealed record KeyboardTextBinding
{
    public string Text { get; init; } = string.Empty;
    public IReadOnlyList<string> GuestKeys { get; init; } = [];
    public string? Notes { get; init; }
}

public sealed record KeyboardProfileValidationResult(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;
}

public static class KeyboardProfileSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static KeyboardProfile Deserialize(string json) =>
        JsonSerializer.Deserialize<KeyboardProfile>(json, Options)
        ?? throw new InvalidDataException("Keyboard profile JSON deserialized to null.");

    public static string Serialize(KeyboardProfile profile) =>
        JsonSerializer.Serialize(profile, Options);

    public static KeyboardProfileValidationResult Validate(KeyboardProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var errors = new List<string>();
        var warnings = new List<string>();

        if (profile.SchemaVersion != KeyboardProfile.CurrentSchemaVersion)
            errors.Add($"Unsupported schemaVersion '{profile.SchemaVersion}' (expected {KeyboardProfile.CurrentSchemaVersion}).");
        if (string.IsNullOrWhiteSpace(profile.MachineId))
            errors.Add("machineId is required.");
        if (string.IsNullOrWhiteSpace(profile.ProfileId))
            errors.Add("profileId is required.");

        var guestIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in profile.GuestKeys)
        {
            if (string.IsNullOrWhiteSpace(key.Id))
            {
                errors.Add("Guest key entry has empty id.");
                continue;
            }
            if (!guestIds.Add(key.Id))
                errors.Add($"Duplicate guest key id '{key.Id}'.");

            switch (key.Hardware.Kind)
            {
                case "matrix":
                    if (key.Hardware.Column is null || key.Hardware.Row is null)
                        errors.Add($"Matrix guest key '{key.Id}' must specify column and row.");
                    else if (profile.Matrix is { } m
                        && ((uint)key.Hardware.Column.Value >= (uint)m.Columns || (uint)key.Hardware.Row.Value >= (uint)m.Rows))
                        errors.Add($"Matrix guest key '{key.Id}' ({key.Hardware.Column},{key.Hardware.Row}) is outside {m.Columns}x{m.Rows}.");
                    break;
                case "scancode":
                case "protocol":
                case "gamepad":
                    if (string.IsNullOrWhiteSpace(key.Hardware.Code))
                        errors.Add($"Guest key '{key.Id}' with hardware.kind '{key.Hardware.Kind}' must specify code.");
                    break;
                case "signal":
                    if (string.IsNullOrWhiteSpace(key.Hardware.Signal))
                        errors.Add($"Guest key '{key.Id}' with hardware.kind 'signal' must specify signal.");
                    break;
                default:
                    errors.Add($"Guest key '{key.Id}' has unknown hardware.kind '{key.Hardware.Kind}'.");
                    break;
            }
        }

        var boundKeys = new HashSet<string>(StringComparer.Ordinal);
        var hostChordKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var binding in profile.Bindings)
        {
            if (!PcKeyParser.TryParse(binding.HostKey, out _))
                errors.Add($"Binding references unknown hostKey '{binding.HostKey}'.");

            if (binding.GuestKeys.Count == 0)
                errors.Add($"Binding for '{binding.HostKey}' has no guestKeys.");

            foreach (var g in binding.GuestKeys)
            {
                if (!guestIds.Contains(g))
                    errors.Add($"Binding for '{binding.HostKey}' references unknown guest key '{g}'.");
                else
                    boundKeys.Add(g);
            }

            var normMods = string.Join("+", binding.Modifiers.OrderBy(static m => m, StringComparer.OrdinalIgnoreCase));
            var chordKey = $"{binding.HostKey}|{normMods}";
            if (!hostChordKeys.Add(chordKey))
                errors.Add($"Duplicate binding for host chord '{chordKey}'.");
        }

        foreach (var textBinding in profile.TextBindings)
        {
            if (string.IsNullOrEmpty(textBinding.Text))
                errors.Add("textBinding has empty text.");
            foreach (var g in textBinding.GuestKeys)
            {
                if (!guestIds.Contains(g))
                    errors.Add($"textBinding for '{textBinding.Text}' references unknown guest key '{g}'.");
            }
        }

        foreach (var g in guestIds)
        {
            if (!boundKeys.Contains(g))
                warnings.Add($"Guest key '{g}' is not referenced by any host binding.");
        }

        return new KeyboardProfileValidationResult(errors, warnings);
    }
}
