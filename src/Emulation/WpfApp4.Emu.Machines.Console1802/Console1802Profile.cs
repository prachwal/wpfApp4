namespace WpfApp4.Emu.Machines.Console1802;

/// <summary>The machine has one model; profiles select the CPU clock.</summary>
public sealed record Console1802Profile(string Id, string DisplayName, int ClockHz)
{
    public static IReadOnlyList<Console1802Profile> All { get; } =
    [
        new("console1802-1mhz", "CDP1802 Console (1 MHz)", 1_000_000),
        new("console1802-2mhz", "CDP1802 Console (2 MHz)", 2_000_000),
        new("console1802-4mhz", "CDP1802 Console (4 MHz)", 4_000_000),
    ];

    public static Console1802Profile? FindById(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
