namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaProfile(string Id, string DisplayNameKey, int SlowRamBytes, int CpuClockHz)
{
    public const int ChipRamBytes = 512 * 1024;
    public const int LinesPerFrame = 312;
    public const int LinesPerLongFrame = 313;
    public const int CpuCyclesPerLine = 454;
    /// <summary>HiRes dots; a LoRes pixel fills two of them.</summary>
    public const int Width = 640;
    /// <summary>Frame rows: two per picture line, so an interlaced picture keeps its shape.</summary>
    public const int Height = 512;
    /// <summary>Picture lines of the standard PAL display window ($2C to $12B).</summary>
    public const int PictureLines = 256;
    /// <summary>Beam line of the first picture row: the standard PAL display window starts at $2C.</summary>
    public const int FirstVisibleLine = 0x2C;
    public const int FrameCycles = LinesPerFrame * CpuCyclesPerLine;
    public const int LongFrameCycles = LinesPerLongFrame * CpuCyclesPerLine;
    public static readonly IReadOnlyList<AmigaProfile> All =
    [
        new("a500-pal-512k", "Amiga_ProfileA500_512K", 0, 7_093_790),
        new("a500-pal-1m", "Amiga_ProfileA500_1M", 512 * 1024, 7_093_790)
    ];
    public double FramesPerSecond => (double)CpuClockHz / FrameCycles;
}
