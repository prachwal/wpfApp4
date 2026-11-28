namespace WpfApp4.Emu.Machines.Cpm;

public enum CpmCpu
{
    I8080,
    Z80,
}

/// <summary>The two processors CP/M 2.2 programs were written for.</summary>
public sealed record CpmProfile(string Id, string DisplayName, CpmCpu Cpu, int ClockHz)
{
    public static IReadOnlyList<CpmProfile> All { get; } =
    [
        new("cpm-z80", "CP/M · Zilog Z80 (4 MHz)", CpmCpu.Z80, 4_000_000),
        new("cpm-8080", "CP/M · Intel 8080 (2 MHz)", CpmCpu.I8080, 2_000_000),
    ];

    public static CpmProfile? FindById(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
