using WpfApp4.Emu.Abstractions.Configuration;

namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>
/// Zasady z docs/emulation/machine-configurations.md. Zgłasza: <c>unknown-board</c>, <c>unknown-slot</c>, <c>duplicate-component</c> (tylko
/// elementy bez gniazda), <c>instance-limit</c> (więcej egzemplarzy niż <see cref="ComponentDescriptor.MaxInstances"/>), <c>bad-setting</c>,
/// <c>jumper-value</c> oraz kolizje zasobów (<c>io-overlap</c>, <c>irq-conflict</c>, <c>dma-conflict</c>, <c>memory-overlap</c>): błędy, bo w ISA linia
/// nie jest współdzielona. Zasoby liczone są per egzemplarz (karta w gnieździe), więc dwie karty szeregowe o tym samym adresie kolidują.
/// <see cref="ConfigurationIssue.Args"/>: identyfikatory i wartości (np. <c>[cardId, otherCardId]</c>), bez tekstu; host składa komunikat.
/// </summary>
public sealed class ConfigurationValidator(ConfigurationCatalog catalog) : IConfigurationValidator
{
    public ConfigurationValidation Validate(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var issues = new List<ConfigurationIssue>();
        var board = catalog.Board(configuration.BoardKey);
        if (board is null)
        {
            issues.Add(Error("unknown-board", [configuration.BoardKey]));
            return new(issues);
        }

        foreach (var (key, value) in configuration.Parameters ?? new Dictionary<string, string>())
        {
            if (key == MachineConfiguration.KeyboardMonitorParameter) continue;
            var declared = board.ParameterList.FirstOrDefault(parameter => string.Equals(parameter.Key, key, StringComparison.Ordinal));
            if (declared is null)
                issues.Add(Error("parameter-unknown", [key], parameterKey: key));
            else if (!BoardParameters.Accepts(board, declared, value))
                issues.Add(declared.Kind == ParameterKind.RomSet
                    ? Error("romset-unknown", [value], parameterKey: key)
                    : Error("parameter-value", [key, value], parameterKey: key));
        }

        // RAM tylko gdy płyta deklaruje listę i konfiguracja ją ustawia.
        if (configuration.RamKb is { } ram && board.RamKb.Count > 0 && !board.RamKb.Contains(ram))
            issues.Add(Error("ram-value", [ram.ToString(System.Globalization.CultureInfo.InvariantCulture), board.Key]));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var occupiedSlots = new Dictionary<string, string>(StringComparer.Ordinal);
        var groups = new Dictionary<string, List<PlacedComponent>>(StringComparer.Ordinal);
        var instances = new Dictionary<string, int>(StringComparer.Ordinal);
        var claims = new List<ResourceClaim>();
        var owners = new Dictionary<string, PlacedComponent>(StringComparer.Ordinal);
        for (var index = 0; index < configuration.Components.Count; index++)
        {
            var placed = configuration.Components[index];
            var descriptor = catalog.Component(placed.ComponentId);
            if (descriptor is null)
            {
                issues.Add(Error("unknown-component", [placed.ComponentId], placed.ComponentId));
                continue;
            }
            if (placed.SlotId is null && !seen.Add(descriptor.Id))
                issues.Add(Error("duplicate-component", [descriptor.Id], placed.ComponentId));

            instances[descriptor.Id] = instances.GetValueOrDefault(descriptor.Id) + 1;
            if (instances[descriptor.Id] == descriptor.MaxInstances + 1)
                issues.Add(Error("instance-limit", [descriptor.Id, descriptor.MaxInstances.ToString(System.Globalization.CultureInfo.InvariantCulture)], placed.ComponentId, placed.SlotId));

            if (!descriptor.Boards.Contains(board.Key, StringComparer.OrdinalIgnoreCase))
                issues.Add(Error("board-mismatch", [descriptor.Id, board.Key], placed.ComponentId));

            if (descriptor.RequiredBus is { } bus)
                CheckSlot(board, bus, placed, descriptor, occupiedSlots, issues);
            else if (placed.SlotId is not null)
                issues.Add(Error("bus-mismatch", [descriptor.Id], placed.ComponentId, placed.SlotId));

            foreach (var required in descriptor.Requires.Where(required => !configuration.Has(required)))
                issues.Add(Error("requires", [descriptor.Id, required], placed.ComponentId));

            if (descriptor.ExclusiveGroup is { } group)
            {
                if (!groups.TryGetValue(group, out var members)) groups[group] = members = [];
                members.Add(placed);
            }

            var owner = $"{placed.ComponentId}#{index}";
            owners[owner] = placed;
            claims.AddRange(PlacedSettings.Claims(descriptor, placed).Select(claim => claim with { Owner = owner }));
            CheckJumpers(descriptor, placed, issues);
            CheckAttachments(descriptor, placed, issues);
        }

        // Elementy wbudowane płyty (np. PS/2) są zawsze obecne; bez nich płyta nie ma kontrolera ani portu.
        foreach (var planar in board.PlanarList.Where(id => !seen.Contains(id)))
            issues.Add(Error("planar-required", [planar], planar));

        foreach (var members in groups.Values.Where(members => members.Count > 1))
            foreach (var extra in members.Skip(1))
                issues.Add(Error("exclusive-group", [extra.ComponentId, members[0].ComponentId], extra.ComponentId, extra.SlotId));

        foreach (var conflict in ResourceArbiter.Instance.Check(claims))
        {
            var code = conflict.A.Kind switch
            {
                ResourceKind.PortRange => "io-overlap",
                ResourceKind.Irq => "irq-conflict",
                ResourceKind.Dma => "dma-conflict",
                _ => "memory-overlap"
            };
            var culprit = owners[conflict.B.Owner];
            issues.Add(Error(code, [owners[conflict.A.Owner].ComponentId, culprit.ComponentId], culprit.ComponentId, culprit.SlotId));
        }

        return new(issues);
    }

    /// <summary>Sprawdza także dostępność wybranego ROM-u przed uruchomieniem. Zapis konfiguracji używa Validate.</summary>
    public ConfigurationValidation ValidateForStart(MachineConfiguration configuration, IRomSetCatalog romSets)
    {
        ArgumentNullException.ThrowIfNull(romSets);
        var validation = Validate(configuration);
        if (catalog.Board(configuration.BoardKey) is not { } board) return validation;
        var issues = validation.Issues.ToList();
        foreach (var parameter in board.ParameterList.Where(item => item.Kind == ParameterKind.RomSet))
        {
            var id = configuration.Parameter(parameter.Key, parameter.Default)!;
            if (!BoardParameters.Accepts(board, parameter, id))
            {
                if (!issues.Any(issue => issue.ParameterKey == parameter.Key))
                    issues.Add(Error("romset-unknown", [id], parameterKey: parameter.Key));
            }
            else
            {
                var status = romSets.Check(board.Key, id);
                if (status is not { IsAvailable: true })
                    issues.Add(Error("romset-missing", [id, string.Join(", ", status?.Missing ?? [])], parameterKey: parameter.Key));
            }
        }
        return new(issues);
    }

    /// <summary>Wartości zworek: klucz musi być zworką karty, a wartość jedną z jej opcji (<c>jumper-value</c>).</summary>
    private static void CheckJumpers(ComponentDescriptor card, PlacedComponent placed, List<ConfigurationIssue> issues)
    {
        if (placed.Settings is null) return;
        foreach (var (key, text) in placed.Settings)
        {
            var jumper = card.JumperList.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));
            if (jumper is null)
            {
                issues.Add(Error("bad-setting", [card.Id, key], placed.ComponentId, placed.SlotId));
                continue;
            }
            if (!PlacedSettings.TryParse(text, out var value) || jumper.Options.All(option => PlacedSettings.OptionValue(option) != value))
                issues.Add(Error("jumper-value", [card.Id, key, text], placed.ComponentId, placed.SlotId));
        }
    }

    /// <summary>Podpięte urządzenia: złącze musi istnieć na karcie, rodzaj i lista kart muszą pasować, a ustawienia należeć do <see cref="AttachmentDescriptor.SettingKeys"/>.</summary>
    private void CheckAttachments(ComponentDescriptor card, PlacedComponent placed, List<ConfigurationIssue> issues)
    {
        if (placed.Attachments is null) return;
        foreach (var (pointId, attached) in placed.Attachments)
        {
            var point = card.Points.FirstOrDefault(item => string.Equals(item.Id, pointId, StringComparison.Ordinal));
            if (point is null)
            {
                issues.Add(Error("attachment-point", [card.Id, pointId], placed.ComponentId, placed.SlotId));
                continue;
            }
            var device = catalog.Attachment(attached.AttachmentId);
            if (device is null)
            {
                issues.Add(Error("attachment-unknown", [attached.AttachmentId], placed.ComponentId, placed.SlotId));
                continue;
            }
            if (device.Kind != point.Kind)
                issues.Add(Error("attachment-kind", [device.Id, point.Kind], placed.ComponentId, placed.SlotId));
            else if (point.Devices is { } allowed && !allowed.Contains(device.Id, StringComparer.OrdinalIgnoreCase))
                issues.Add(Error("attachment-card", [device.Id, card.Id], placed.ComponentId, placed.SlotId));
            else if (device.Cards.Count > 0 && !device.Cards.Contains(card.Id, StringComparer.OrdinalIgnoreCase))
                issues.Add(Error("attachment-card", [device.Id, card.Id], placed.ComponentId, placed.SlotId));

            foreach (var key in attached.Settings?.Keys ?? [])
            {
                if (device.SettingKeys is null || !device.SettingKeys.Contains(key, StringComparer.Ordinal))
                    issues.Add(Error("bad-setting", [device.Id, key], placed.ComponentId, placed.SlotId));
            }
        }
    }

    private static void CheckSlot(BoardSpec board, SlotBus bus, PlacedComponent placed, ComponentDescriptor descriptor,
        Dictionary<string, string> occupiedSlots, List<ConfigurationIssue> issues)
    {
        if (placed.SlotId is null)
        {
            issues.Add(Error("no-slot", [descriptor.Id], placed.ComponentId));
            return;
        }
        var slot = board.Slots.FirstOrDefault(item => string.Equals(item.Id, placed.SlotId, StringComparison.Ordinal));
        if (slot is null)
        {
            issues.Add(Error("unknown-slot", [placed.SlotId], placed.ComponentId, placed.SlotId));
            return;
        }
        if (!Fits(bus, slot.Bus))
            issues.Add(Error("bus-mismatch", [descriptor.Id, bus.ToString(), slot.Bus.ToString()], placed.ComponentId, placed.SlotId));
        if (occupiedSlots.TryGetValue(slot.Id, out var other))
            issues.Add(Error("slot-occupied", [slot.Id, other], placed.ComponentId, placed.SlotId));
        else
            occupiedSlots[slot.Id] = placed.ComponentId;
    }

    /// <summary>Zgodność karty z gniazdem: ISA 8-bit pasuje też do 16-bit, MCA tylko do MCA.</summary>
    internal static bool Fits(SlotBus card, SlotBus slot) =>
        card == slot || (card == SlotBus.Isa8 && slot == SlotBus.Isa16);

    private static ConfigurationIssue Error(string code, string[] args, string? componentId = null, string? slotId = null, string? parameterKey = null) =>
        new(ConfigurationIssueSeverity.Error, code, args, componentId, slotId, parameterKey);
}
