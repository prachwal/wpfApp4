using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes;

/// <summary>A NES machine profile (stage 1: NTSC and PAL).</summary>
public sealed record NesProfile(string Id, string DisplayNameKey, NesRegionTiming Timing)
{
    public static readonly IReadOnlyList<NesProfile> All =
    [
        new("nes-ntsc", "Nes_ProfileNtsc", NesRegionTiming.Ntsc),
        new("nes-pal", "Nes_ProfilePal", NesRegionTiming.Pal)
    ];

    public double FramesPerSecond => Timing.MasterClockHz / (double)Timing.MasterClocksPerFrame;
}
