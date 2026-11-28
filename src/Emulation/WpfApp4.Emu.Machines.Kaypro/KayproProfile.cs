namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// Hardware and boot-ROM profile descriptor for Kaypro II / 4 variants.
/// </summary>
public sealed record KayproProfile(
    string Id,
    string DisplayName,
    string? RomFileName,
    bool Kaypro4Model,
    long ClockHz,
    long FrameCycles)
{
    public const long DefaultClockHz = 2_500_000;
    public const long DefaultFrameCycles = 41_667;

    public static KayproProfile Kaypro2Builtin { get; } = new(
        "kaypro2-builtin",
        "Kaypro II (Built-in ROM)",
        RomFileName: null,
        Kaypro4Model: false,
        ClockHz: DefaultClockHz,
        FrameCycles: DefaultFrameCycles);

    public static KayproProfile Kaypro2Rom { get; } = new(
        "kaypro2-rom",
        "Kaypro II (81-149C ROM)",
        RomFileName: "kaypro-81-149c.bin",
        Kaypro4Model: false,
        ClockHz: DefaultClockHz,
        FrameCycles: DefaultFrameCycles);

    public static KayproProfile Kaypro4Rom { get; } = new(
        "kaypro4-rom",
        "Kaypro 4 (81-146 ROM)",
        RomFileName: "kaypro-81-146.bin",
        Kaypro4Model: true,
        ClockHz: DefaultClockHz,
        FrameCycles: DefaultFrameCycles);

    public static IReadOnlyList<KayproProfile> All { get; } =
    [
        Kaypro2Builtin,
        Kaypro2Rom,
        Kaypro4Rom
    ];

    public static KayproProfile? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
    }
}
