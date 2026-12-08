namespace WpfApp4.Emu.Machines.AppleLisa;

public sealed record AppleLisaProfile(string Id, string DisplayNameKey, string RomFileName, int RamBytes, bool HasWidget)
{
    public const int MasterClockHz = 20_375_040;
    public const int CpuClockHz = MasterClockHz / 4;
    public const int Width = 720;
    public const int Height = 364;
    public static IReadOnlyList<AppleLisaProfile> All { get; } =
    [
        new("lisa2-5", "AppleLisa_Profile_Lisa2_5", "boot_h.rom", 512 * 1024, false),
        new("lisa2-10", "AppleLisa_Profile_Lisa2_10", "boot_h.rom", 1024 * 1024, true)
    ];
}
