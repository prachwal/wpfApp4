namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>
/// Hardware and ROM profile descriptor for Atari 800, 800XL and 65XE configurations.
/// ROM lists are in priority order; the first file found in <c>roms/atari800</c> wins.
/// On XL/XE machines BASIC is a built-in ROM; on the 800 it is an optional left-slot cartridge.
/// </summary>
public sealed record Atari800Profile(
    string Id,
    string DisplayName,
    bool IsXl,
    bool IsPal,
    int RamKb,
    IReadOnlyList<string> OsRomFileNames,
    IReadOnlyList<string> BasicRomFileNames)
{
    public const int BasicRomSizeBytes = 8_192;
    public const int NtscCyclesPerFrame = 114 * 262; // 29,868 cycles @ 59.92 Hz
    public const int PalCyclesPerFrame = 114 * 312;  // 35,568 cycles @ 49.86 Hz

    public int OsRomSizeBytes => IsXl ? 16_384 : 10_240;

    public int ClockHz => IsPal ? Atari800Bus.PalClockHz : Atari800Bus.NtscClockHz;

    public int CyclesPerFrame => IsPal ? PalCyclesPerFrame : NtscCyclesPerFrame;

    public double NominalFps => (double)ClockHz / CyclesPerFrame;

    // Oryginalny ROM (nazwy z popularnych paczek) ma pierwszeństwo przed wolnym zamiennikiem Altirra.
    private static readonly string[] XlOsRoms = ["ATARIXL.ROM", "altirraos-xl.rom"];
    private static readonly string[] BasicRoms = ["ATARIBAS.ROM", "altirra-basic.rom"];

    public static Atari800Profile Atari800XlNtsc { get; } = new(
        "atari800xl-ntsc", "Atari 800XL (NTSC)", IsXl: true, IsPal: false, RamKb: 64, XlOsRoms, BasicRoms);

    public static Atari800Profile Atari800XlPal { get; } = new(
        "atari800xl-pal", "Atari 800XL (PAL)", IsXl: true, IsPal: true, RamKb: 64, XlOsRoms, BasicRoms);

    public static Atari800Profile Atari130XeNtsc { get; } = new(
        "atari130xe-ntsc", "Atari 130XE (NTSC)", IsXl: true, IsPal: false, RamKb: 128, XlOsRoms, BasicRoms);

    public static Atari800Profile Atari130XePal { get; } = new(
        "atari130xe-pal", "Atari 130XE (PAL)", IsXl: true, IsPal: true, RamKb: 128, XlOsRoms, BasicRoms);

    public static Atari800Profile Atari65XePal { get; } = new(
        "atari65xe-pal", "Atari 65XE (PAL)", IsXl: true, IsPal: true, RamKb: 64, XlOsRoms, BasicRoms);

    public static Atari800Profile Atari800Altirra { get; } = new(
        "atari800-altirra", "Atari 800 (Altirra OS)", IsXl: false, IsPal: false, RamKb: 48,
        ["atari800-altirra-os.rom"], ["altirra-basic.rom"]);

    // ATARIOSB.ROM z paczek BIOS bywa przeróbką z Xformera, dlatego jest ostatni w kolejności.
    public static Atari800Profile Atari800OsB { get; } = new(
        "atari800-osb", "Atari 800 (OS-B NTSC)", IsXl: false, IsPal: false, RamKb: 48,
        ["atari800-os-b-ntsc.rom", "ATARIOSB.ROM"], BasicRoms);

    public static Atari800Profile Atari800OsAPal { get; } = new(
        "atari800-osa-pal", "Atari 800 (OS-A PAL)", IsXl: false, IsPal: true, RamKb: 48,
        ["ATARIOSA.ROM"], BasicRoms);

    public static IReadOnlyList<Atari800Profile> All { get; } =
    [
        Atari800XlNtsc,
        Atari800XlPal,
        Atari130XeNtsc,
        Atari130XePal,
        Atari65XePal,
        Atari800Altirra,
        Atari800OsB,
        Atari800OsAPal
    ];

    public static Atari800Profile? FindById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
