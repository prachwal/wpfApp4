namespace WpfApp4.Emu.Machines.Console68000;

public sealed record Console68000Profile(string Id, string DisplayName, int ClockHz)
{
    public static IReadOnlyList<Console68000Profile> All { get; } =
    [
        new("console68000-4mhz", "68000 Console (4 MHz)", 4_000_000),
        new("console68000-8mhz", "68000 Console (8 MHz)", 8_000_000),
        new("console68000-16mhz", "68000 Console (16 MHz)", 16_000_000),
    ];

    public static Console68000Profile? FindById(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
