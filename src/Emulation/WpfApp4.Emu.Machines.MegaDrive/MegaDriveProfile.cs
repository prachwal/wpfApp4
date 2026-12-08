namespace WpfApp4.Emu.Machines.MegaDrive;

public sealed record MegaDriveProfile(string Id, string DisplayNameKey, bool IsPal, int LinesPerFrame, int VisibleLines, int MasterClockHz)
{
    public const int CpuClockDivisor = 7;
    public const int Z80ClockDivisor = 15;
    public static readonly IReadOnlyList<MegaDriveProfile> All =
    [
        new("megadrive-ntsc", "MegaDrive_ProfileNtsc", false, 262, 224, 53_693_175),
        new("megadrive-pal", "MegaDrive_ProfilePal", true, 313, 240, 53_203_424)
    ];
    public int CpuClockHz => MasterClockHz / CpuClockDivisor;
    public int Z80ClockHz => MasterClockHz / Z80ClockDivisor;
    public double FramesPerSecond => (double)MasterClockHz / (3420 * LinesPerFrame);
}
