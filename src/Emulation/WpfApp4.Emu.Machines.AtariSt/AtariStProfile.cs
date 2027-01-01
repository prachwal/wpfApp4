namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStProfile(
    string Id,
    string DisplayNameKey,
    int RamBytes,
    bool IsMono,
    int CpuClockHz,
    int LinesPerFrame,
    int CyclesPerLine,
    bool HasDefaultAcsiHdd = false,
    string[]? PreferredRomFileNames = null)
{
    public const int TosRomBytes = 192 * 1024;
    public const int Tos256RomBytes = 256 * 1024;
    public const int Tos512RomBytes = 512 * 1024;

    public static bool IsValidRomLength(int length) =>
        length is TosRomBytes or Tos256RomBytes or Tos512RomBytes;

    private static readonly string[] Tos162Roms = ["tos162us.img", "tos162.img", "tos162uk.img"];
    private static readonly string[] Tos206Roms = ["tos206uk.img", "tos206us.img", "tos206.img"];

    public static readonly IReadOnlyList<AtariStProfile> All =
    [
        new("st-520-pal", "AtariSt_Profile_520Pal", 512 * 1024, false, 8_021_247, 313, 512),
        new("st-520-ntsc", "AtariSt_Profile_520Ntsc", 512 * 1024, false, 8_021_247, 263, 512),
        new("st-1040-pal", "AtariSt_Profile_1040Pal", 1024 * 1024, false, 8_021_247, 313, 512),
        new("st-1040-ntsc", "AtariSt_Profile_1040Ntsc", 1024 * 1024, false, 8_021_247, 263, 512),
        new("st-1040-pal-hdd", "AtariSt_Profile_1040PalHdd", 1024 * 1024, false, 8_021_247, 313, 512, HasDefaultAcsiHdd: true),
        new("st-1040-mono", "AtariSt_Profile_1040Mono", 1024 * 1024, true, 8_021_247, 501, 224),
        new("st-1040-mono-hdd", "AtariSt_Profile_1040MonoHdd", 1024 * 1024, true, 8_021_247, 501, 224, HasDefaultAcsiHdd: true),
        new("st-mega-2-hdd", "AtariSt_Profile_Mega2Hdd", 2048 * 1024, false, 8_021_247, 313, 512, HasDefaultAcsiHdd: true),
        new("st-mega-4-hdd", "AtariSt_Profile_Mega4Hdd", 4096 * 1024, false, 8_021_247, 313, 512, HasDefaultAcsiHdd: true),
        new("st-1040-tos162", "AtariSt_Profile_1040Tos162", 1024 * 1024, false, 8_021_247, 313, 512, PreferredRomFileNames: Tos162Roms),
        new("st-1040-tos206", "AtariSt_Profile_1040Tos206", 1024 * 1024, false, 8_021_247, 313, 512, PreferredRomFileNames: Tos206Roms),
        new("st-1040-tos206-hdd", "AtariSt_Profile_1040Tos206Hdd", 1024 * 1024, false, 8_021_247, 313, 512, HasDefaultAcsiHdd: true, PreferredRomFileNames: Tos206Roms),
        new("st-mega-4-tos206-hdd", "AtariSt_Profile_Mega4Tos206Hdd", 4096 * 1024, false, 8_021_247, 313, 512, HasDefaultAcsiHdd: true, PreferredRomFileNames: Tos206Roms)
    ];
}
