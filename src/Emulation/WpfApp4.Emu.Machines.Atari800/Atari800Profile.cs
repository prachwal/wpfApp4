namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>
/// Hardware and ROM profile descriptor for Atari 800 and 800XL configurations.
/// </summary>
public sealed record Atari800Profile(
    string Id,
    string DisplayName,
    bool IsXl,
    bool IsPal,
    int RamKb,
    string OsRomFileName,
    int OsRomSizeBytes,
    string? BasicRomFileName,
    int BasicRomSizeBytes)
{
    public const int NtscCyclesPerFrame = 114 * 262; // 29,868 cycles @ 59.92 Hz
    public const int PalCyclesPerFrame = 114 * 312;  // 35,568 cycles @ 49.86 Hz

    public int ClockHz => IsPal ? Atari800Bus.PalClockHz : Atari800Bus.NtscClockHz;

    public int CyclesPerFrame => IsPal ? PalCyclesPerFrame : NtscCyclesPerFrame;

    public double NominalFps => (double)ClockHz / CyclesPerFrame;

    public static Atari800Profile Atari800XlNtsc { get; } = new(
        "atari800xl-ntsc",
        "Atari 800XL (NTSC)",
        IsXl: true,
        IsPal: false,
        RamKb: 64,
        OsRomFileName: "altirraos-xl.rom",
        OsRomSizeBytes: 16_384,
        BasicRomFileName: "altirra-basic.rom",
        BasicRomSizeBytes: 8_192);

    public static Atari800Profile Atari800XlPal { get; } = new(
        "atari800xl-pal",
        "Atari 800XL (PAL)",
        IsXl: true,
        IsPal: true,
        RamKb: 64,
        OsRomFileName: "altirraos-xl.rom",
        OsRomSizeBytes: 16_384,
        BasicRomFileName: "altirra-basic.rom",
        BasicRomSizeBytes: 8_192);

    public static Atari800Profile Atari800Altirra { get; } = new(
        "atari800-altirra",
        "Atari 800 (Altirra OS)",
        IsXl: false,
        IsPal: false,
        RamKb: 48,
        OsRomFileName: "atari800-altirra-os.rom",
        OsRomSizeBytes: 10_240,
        BasicRomFileName: null,
        BasicRomSizeBytes: 0);

    public static Atari800Profile Atari800OsB { get; } = new(
        "atari800-osb",
        "Atari 800 (OS-B NTSC)",
        IsXl: false,
        IsPal: false,
        RamKb: 48,
        OsRomFileName: "atari800-os-b-ntsc.rom",
        OsRomSizeBytes: 10_240,
        BasicRomFileName: null,
        BasicRomSizeBytes: 0);

    public static IReadOnlyList<Atari800Profile> All { get; } =
    [
        Atari800XlNtsc,
        Atari800XlPal,
        Atari800Altirra,
        Atari800OsB
    ];

    public static Atari800Profile? FindById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
