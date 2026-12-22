namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>Result of an edit: the new configuration, or <see cref="Error"/> (a stable code, English) and nothing changed.</summary>
public sealed record EditResult(MachineConfiguration? Configuration, string? Error = null, string? Detail = null)
{
    public bool Ok => Configuration is not null;
}

/// <summary>
/// Small, pure edits of a <see cref="MachineConfiguration"/> (place or remove a card, set a jumper, attach a device) shared by
/// MCP (<c>machine_configure place/jumper/attach</c>), the expansion bridge of a machine module and, later, the designer window.
/// An edit checks only what it needs to make sense (the card exists, the slot is free and fits); the validator still judges the result.
/// Error codes: <c>unknown-card</c>, <c>unknown-board</c>, <c>wrong-board</c>, <c>already-present</c>, <c>no-free-slot</c>, <c>unknown-slot</c>,
/// <c>slot-occupied</c>, <c>bus-mismatch</c>, <c>not-present</c>, <c>built-in</c>, <c>unknown-jumper</c>, <c>jumper-value</c>,
/// <c>unknown-point</c>, <c>unknown-device</c>, <c>device-not-allowed</c>, <c>ram-value</c>, <c>clock-value</c>, <c>unknown-parameter</c>, <c>parameter-value</c>.
/// </summary>
public static class ConfigurationEdits
{
    /// <summary>Puts a card in <paramref name="slotId"/> or, when it is null, in the first free slot that fits (board order).</summary>
    public static EditResult Place(ConfigurationCatalog catalog, MachineConfiguration configuration, string cardId, string? slotId = null,
        IReadOnlyDictionary<string, string>? settings = null)
    {
        if (catalog.Component(cardId) is not { } card) return Fail("unknown-card", cardId);
        if (catalog.Board(configuration.BoardKey) is not { } board) return Fail("unknown-board", configuration.BoardKey);
        if (!card.Boards.Contains(board.Key, StringComparer.OrdinalIgnoreCase)) return Fail("wrong-board", cardId);
        if (configuration.Components.Count(item => Same(item.ComponentId, card.Id)) >= (card.RequiredBus is null ? 1 : card.MaxInstances))
            return Fail("already-present", cardId);

        string? slot = null;
        if (card.RequiredBus is { } bus)
        {
            HashSet<string> taken = [.. configuration.Components.Where(item => item.SlotId is not null).Select(item => item.SlotId!)];
            if (slotId is not null)
            {
                SlotSpec? wanted = board.Slots.FirstOrDefault(item => item.Id == slotId);
                if (wanted is null) return Fail("unknown-slot", slotId);
                if (!Fits(bus, wanted.Bus)) return Fail("bus-mismatch", slotId);
                if (taken.Contains(slotId)) return Fail("slot-occupied", slotId);
                slot = slotId;
            }
            else
            {
                slot = board.Slots.FirstOrDefault(item => Fits(bus, item.Bus) && !taken.Contains(item.Id))?.Id;
                if (slot is null) return Fail("no-free-slot", cardId);
            }
        }
        else if (slotId is not null)
        {
            return Fail("bus-mismatch", slotId);
        }

        PlacedComponent placed = new(card.Id, slot, settings is { Count: > 0 } ? settings : null);
        return new(configuration with { Components = [.. configuration.Components, placed] });
    }

    /// <summary>Takes a card out. Elements built into the board (<see cref="BoardSpec.PlanarList"/>) cannot be removed.</summary>
    public static EditResult Remove(ConfigurationCatalog catalog, MachineConfiguration configuration, string cardId, string? slotId = null)
    {
        if (catalog.Board(configuration.BoardKey) is { } board && board.PlanarList.Contains(cardId, StringComparer.OrdinalIgnoreCase))
            return Fail("built-in", cardId);
        if (Find(configuration, cardId, slotId) is not { } placed) return Fail("not-present", cardId);
        return new(configuration with { Components = [.. configuration.Components.Where(item => !ReferenceEquals(item, placed))] });
    }

    /// <summary>Sets a jumper to one of its options (the option's text or its number, "0x3F8" or "1016").</summary>
    public static EditResult SetJumper(ConfigurationCatalog catalog, MachineConfiguration configuration, string cardId, string? slotId, string key, string value)
    {
        if (Find(configuration, cardId, slotId) is not { } placed) return Fail("not-present", cardId);
        if (catalog.Component(cardId) is not { } card) return Fail("unknown-card", cardId);
        JumperSpec? jumper = card.JumperList.FirstOrDefault(item => item.Key == key);
        if (jumper is null) return Fail("unknown-jumper", key);
        JumperOption? option = jumper.Options.FirstOrDefault(item => item.Value == value)
            ?? (PlacedSettings.TryParse(value, out int number) ? jumper.Options.FirstOrDefault(item => PlacedSettings.OptionValue(item) == number) : null);
        if (option is null) return Fail("jumper-value", value, string.Join(", ", jumper.Options.Select(item => item.Value)));
        Dictionary<string, string> settings = new(placed.Settings ?? new Dictionary<string, string>()) { [key] = option.Value };
        return Replace(configuration, placed, placed with { Settings = settings });
    }

    /// <summary>Connects a device to a connector of a placed card; a device already there is replaced.</summary>
    public static EditResult Attach(ConfigurationCatalog catalog, MachineConfiguration configuration, string cardId, string? slotId, string pointId,
        string attachmentId, IReadOnlyDictionary<string, string>? settings = null)
    {
        if (Find(configuration, cardId, slotId) is not { } placed) return Fail("not-present", cardId);
        if (catalog.Component(cardId) is not { } card) return Fail("unknown-card", cardId);
        if (!card.Points.Any(item => item.Id == pointId)) return Fail("unknown-point", pointId, string.Join(", ", card.Points.Select(item => item.Id)));
        if (catalog.Attachment(attachmentId) is not { } device) return Fail("unknown-device", attachmentId);
        if (!catalog.CompatibleWith(cardId, pointId).Any(item => Same(item.Id, device.Id)))
            return Fail("device-not-allowed", attachmentId, string.Join(", ", catalog.CompatibleWith(cardId, pointId).Select(item => item.Id)));
        Dictionary<string, PlacedAttachment> attachments = new(placed.Attachments ?? new Dictionary<string, PlacedAttachment>())
        {
            [pointId] = new(device.Id, settings is { Count: > 0 } ? settings : null),
        };
        return Replace(configuration, placed, placed with { Attachments = attachments });
    }

    /// <summary>Disconnects the device on a connector.</summary>
    public static EditResult Detach(MachineConfiguration configuration, string cardId, string? slotId, string pointId)
    {
        if (Find(configuration, cardId, slotId) is not { } placed) return Fail("not-present", cardId);
        if (placed.Attachments is null || !placed.Attachments.ContainsKey(pointId)) return Fail("unknown-point", pointId);
        Dictionary<string, PlacedAttachment> attachments = new(placed.Attachments);
        _ = attachments.Remove(pointId);
        return Replace(configuration, placed, placed with { Attachments = attachments.Count == 0 ? null : attachments });
    }

    /// <summary>Sets the board's RAM (KB) and/or clock (Hz) to one of the values the board offers; null leaves it as it is.</summary>
    public static EditResult SetBoard(ConfigurationCatalog catalog, MachineConfiguration configuration, int? ramKb, long? clockHz)
    {
        if (catalog.Board(configuration.BoardKey) is not { } board) return Fail("unknown-board", configuration.BoardKey);
        if (ramKb is { } ram && !board.RamKb.Contains(ram)) return Fail("ram-value", ram.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join(", ", board.RamKb));
        if (clockHz is { } clock && !board.ClocksHz.Contains(clock)) return Fail("clock-value", clock.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join(", ", board.ClocksHz));
        return new(configuration with { RamKb = ramKb ?? configuration.RamKb, ClockHz = clockHz ?? configuration.ClockHz });
    }

    /// <summary>Sets a board parameter (cpu, bios, region...) to one of its listed options.</summary>
    public static EditResult SetParameter(ConfigurationCatalog catalog, MachineConfiguration configuration, string key, string value)
    {
        if (catalog.Board(configuration.BoardKey) is not { } board) return Fail("unknown-board", configuration.BoardKey);
        if (board.ParameterList.FirstOrDefault(item => item.Key == key) is not { } parameter) return Fail("unknown-parameter", key, string.Join(", ", board.ParameterList.Select(item => item.Key)));
        if (!BoardParameters.Accepts(board, parameter, value)) return Fail(parameter.Kind == ParameterKind.RomSet ? "romset-unknown" : "parameter-value", value, string.Join(", ", parameter.Options.Select(item => item.Value)));
        Dictionary<string, string> parameters = new(configuration.Parameters ?? new Dictionary<string, string>()) { [key] = value };
        return new(configuration with { Parameters = parameters });
    }

    /// <summary>The placed card: by slot when given, else the first one with that id.</summary>
    public static PlacedComponent? Find(MachineConfiguration configuration, string cardId, string? slotId = null) =>
        configuration.Components.FirstOrDefault(item => Same(item.ComponentId, cardId) && (slotId is null || item.SlotId == slotId));

    private static EditResult Replace(MachineConfiguration configuration, PlacedComponent old, PlacedComponent replacement) =>
        new(configuration with { Components = [.. configuration.Components.Select(item => ReferenceEquals(item, old) ? replacement : item)] });

    private static EditResult Fail(string error, string detail, string? more = null) => new(null, error, more is null ? detail : $"{detail} ({more})");

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Fits(SlotBus card, SlotBus slot) => card == slot || (card == SlotBus.Isa8 && slot == SlotBus.Isa16);
}
