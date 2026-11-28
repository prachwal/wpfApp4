namespace WpfApp4.Emu.Machines.Apple1;

public enum Apple1FirmwareKind
{
    Woz,
    WozBasic,
    MiniMonitor,
    Krusader,
}

/// <summary>Firmware selection. The hardware is the original 1.022727 MHz board in every profile.</summary>
public sealed record Apple1Profile(string Id, string DisplayName, Apple1FirmwareKind Firmware)
{
    public static IReadOnlyList<Apple1Profile> All { get; } =
    [
        new("apple1-woz", "Apple I · Woz Monitor", Apple1FirmwareKind.Woz),
        new("apple1-basic", "Apple I · Integer BASIC", Apple1FirmwareKind.WozBasic),
        new("apple1-minimonitor", "Apple I · MiniMonitor", Apple1FirmwareKind.MiniMonitor),
        new("apple1-krusader", "Apple I · Krusader", Apple1FirmwareKind.Krusader),
    ];

    public static Apple1Profile? FindById(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
