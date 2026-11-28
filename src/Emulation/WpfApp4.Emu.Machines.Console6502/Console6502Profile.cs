namespace WpfApp4.Emu.Machines.Console6502;

/// <summary>The machine has one model; profiles select the CPU clock.</summary>
public sealed record Console6502Profile(string Id, string DisplayName, int ClockHz)
{
    public static IReadOnlyList<Console6502Profile> All { get; } =
    [
        new("console6502-1mhz", "6502 Console (1 MHz)", 1_000_000),
        new("console6502-2mhz", "6502 Console (2 MHz)", 2_000_000),
        new("console6502-4mhz", "6502 Console (4 MHz)", 4_000_000),
    ];

    public static Console6502Profile? FindById(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
