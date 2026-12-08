namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000Profile(string Id, string DisplayNameKey, int RamBytes, int CpuClockHz)
{
    public const int SramBytes = 16 * 1024;
    public const int GvramBytes = 512 * 1024;
    public const int TvramBytes = 512 * 1024;
    public const int IplRomBytes = 128 * 1024;
    public const int CgRomBytes = 768 * 1024;
    public const int Width = 1024;
    public const int Height = 1024;
    public const int CpuCyclesPerFrameNumerator = 10_000_000;
    public const int FramesPerSecond = 60;
    public static IReadOnlyList<X68000Profile> All { get; } =
    [
        new("x68000-cz600c-10mhz-1m", "X68000_Profile_CZ600C", 1024 * 1024, 10_000_000)
    ];
}
