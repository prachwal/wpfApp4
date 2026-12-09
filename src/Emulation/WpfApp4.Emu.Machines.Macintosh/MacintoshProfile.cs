namespace WpfApp4.Emu.Machines.Macintosh;

public sealed record MacintoshProfile(string Id, string DisplayNameKey, string RomFileName, int RamBytes, int RomBytes, int PramBytes = 20)
{
    public const int CpuClockHz = 7_833_600;
    public static IReadOnlyList<MacintoshProfile> All { get; } =
    [
        new("mac-128k", "Macintosh_Profile_128K", "mac-128k.rom", 128 * 1024, 64 * 1024, 20),
        new("mac-512k", "Macintosh_Profile_512K", "mac-512k.rom", 512 * 1024, 64 * 1024, 20),
        new("mac-plus", "Macintosh_Profile_Plus", "mac-plus.rom", 1024 * 1024, 128 * 1024, 256)
    ];
}
