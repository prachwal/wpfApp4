using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Mapping;

/// <summary>
/// The bridge between the PC module's nine expansions (the ids MCP <c>set_expansion</c> knows) and the configuration: fitting one
/// edits the configuration (a card in the first free slot, a device on a connector), so the configuration is the only truth and a
/// device it provides cannot come back by itself after a restart. Pure; the module applies the result.
/// <c>com1</c> = serial card, <c>serial-mouse</c> = mouse device on its connector, <c>lpt1-printer</c> / <c>parallel-covox</c> = a device
/// on a parallel port (a parallel card is placed when there is none), <c>game-joystick</c> = the multi-I/O card with a joystick on its game
/// connector (that card also carries COM1 and LPT1, as the real one does).
/// </summary>
public static class PcExpansionConfiguration
{
    public const string Com1 = "com1";
    public const string SerialMouse = "serial-mouse";
    public const string LptPrinter = "lpt1-printer";

    private static readonly string[] SerialCards = [CardIds.Serial, CardIds.MultiIo, CardIds.PlanarSerial];
    private static readonly string[] ParallelCards = [CardIds.Parallel, CardIds.MultiIo, CardIds.PlanarParallel];

    /// <summary>The ids this bridge handles.</summary>
    public static readonly IReadOnlyList<string> Ids =
    [
        CardIds.Hdc, CardIds.AdLib, CardIds.SoundBlaster, AttachmentIds.ParallelCovox, AttachmentIds.GameJoystick, Com1, SerialMouse, LptPrinter, PcTileIds.Cassette,
    ];

    /// <summary>The configuration with the expansion fitted (<paramref name="on"/>) or removed; an unchanged one when it already is so.</summary>
    public static EditResult Toggle(ConfigurationCatalog catalog, MachineConfiguration configuration, string id, bool on)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(configuration);
        EditResult result = id switch
        {
            CardIds.Hdc => on && configuration.Has(CardIds.PlanarHdc) ? new(configuration) : Card(catalog, configuration, CardIds.Hdc, on),
            CardIds.AdLib or CardIds.SoundBlaster or PcTileIds.Cassette => Card(catalog, configuration, id, on),
            Com1 => SerialPort(catalog, configuration, on),
            SerialMouse => Device(catalog, configuration, SerialCards, AttachmentIds.SerialMouse, AttachmentKinds.Serial, on, host: null),
            LptPrinter => Device(catalog, configuration, ParallelCards, AttachmentIds.ParallelPrinter, AttachmentKinds.Parallel, on, host: CardIds.Parallel),
            AttachmentIds.ParallelCovox => Device(catalog, configuration, ParallelCards, AttachmentIds.ParallelCovox, AttachmentKinds.Parallel, on, host: CardIds.Parallel),
            AttachmentIds.GameJoystick => Device(catalog, configuration, [CardIds.MultiIo], AttachmentIds.GameJoystick, AttachmentKinds.Game, on, host: CardIds.MultiIo),
            _ => new(null, "unknown-card", id),
        };
        if (!result.Ok || ReferenceEquals(result.Configuration, configuration))
        {
            return result;
        }

        // A change that adds a validator error is refused; errors the configuration already had are not the change's fault.
        HashSet<string> before = Errors(catalog, configuration);
        string? added = Errors(catalog, result.Configuration!).FirstOrDefault(error => !before.Contains(error));
        return added is null ? result : new(null, "conflict", added);
    }

    /// <summary>The <c>Pc_Unavailable_*</c> resource key that says why fitting or removing is refused, or null when it is possible.</summary>
    public static string? UnavailableKey(ConfigurationCatalog catalog, MachineConfiguration configuration, string id, bool on) =>
        Toggle(catalog, configuration, id, on) is { Ok: false, Error: { } error } ? KeyFor(error) : null;

    public static string KeyFor(string error) => error switch
    {
        "no-free-slot" or "slot-occupied" => "Pc_Unavailable_NoFreeSlot",
        "wrong-board" or "unknown-board" or "unknown-card" => "Pc_Unavailable_Board",
        "built-in" => "Pc_Unavailable_BuiltIn",
        "not-present" or "unknown-point" or "unknown-device" or "device-not-allowed" => "Pc_Unavailable_Requires",
        _ => "Pc_Unavailable_Conflict",
    };

    private static EditResult Card(ConfigurationCatalog catalog, MachineConfiguration configuration, string cardId, bool on) =>
        configuration.Has(cardId) == on
            ? new(configuration)
            : on ? ConfigurationEdits.Place(catalog, configuration, cardId) : ConfigurationEdits.Remove(catalog, configuration, cardId);

    private static EditResult SerialPort(ConfigurationCatalog catalog, MachineConfiguration configuration, bool on)
    {
        bool has = SerialCards.Any(configuration.Has);
        if (on)
        {
            return has ? new(configuration) : ConfigurationEdits.Place(catalog, configuration, CardIds.Serial);
        }

        if (!has)
        {
            return new(configuration);
        }

        // Only the serial card can go; the multi-I/O card and the planar port carry more than COM1.
        return configuration.Has(CardIds.Serial) ? ConfigurationEdits.Remove(catalog, configuration, CardIds.Serial) : new(null, "built-in", "com1");
    }

    /// <summary>
    /// A device on the first connector of <paramref name="kind"/> of a card in <paramref name="cards"/>. Fitting places <paramref name="host"/>
    /// when no such card is there (null host: the device needs a port that is already fitted); removing only disconnects the device.
    /// </summary>
    private static EditResult Device(ConfigurationCatalog catalog, MachineConfiguration configuration, string[] cards, string deviceId, string kind, bool on, string? host)
    {
        PlacedComponent? holder = configuration.Components.FirstOrDefault(item => item.Attachments?.Values.Any(a => a.AttachmentId == deviceId) == true
            && cards.Contains(item.ComponentId, StringComparer.OrdinalIgnoreCase));
        if (!on)
        {
            return holder is null
                ? new(configuration)
                : ConfigurationEdits.Detach(configuration, holder.ComponentId, holder.SlotId, PointOf(catalog, holder, deviceId)!);
        }

        if (holder is not null)
        {
            return new(configuration);
        }

        MachineConfiguration current = configuration;
        PlacedComponent? target = cards.Select(card => ConfigurationEdits.Find(current, card)).FirstOrDefault(item => item is not null);
        if (target is null)
        {
            if (host is null)
            {
                return new(null, "not-present", cards[0]);
            }

            EditResult placed = ConfigurationEdits.Place(catalog, configuration, host);
            if (!placed.Ok)
            {
                return placed;
            }

            current = placed.Configuration!;
            target = ConfigurationEdits.Find(current, host)!;
        }

        string? point = catalog.Component(target.ComponentId)?.Points.FirstOrDefault(item => item.Kind == kind)?.Id;
        return point is null ? new(null, "unknown-point", kind) : ConfigurationEdits.Attach(catalog, current, target.ComponentId, target.SlotId, point, deviceId);
    }

    private static string? PointOf(ConfigurationCatalog catalog, PlacedComponent holder, string deviceId) =>
        holder.Attachments!.FirstOrDefault(pair => pair.Value.AttachmentId == deviceId).Key;

    private static HashSet<string> Errors(ConfigurationCatalog catalog, MachineConfiguration configuration) =>
        [.. new ConfigurationValidator(catalog).Validate(configuration).Issues
            .Where(issue => issue.Severity == ConfigurationIssueSeverity.Error)
            .Select(issue => $"{issue.Code}:{string.Join('/', issue.Args)}")];
}
