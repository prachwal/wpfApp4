namespace WpfApp4.Emu.Devices;

/// <summary>Norma telewizyjna komputera C64.</summary>
public enum TvStandard
{
    /// <summary>625 linii, 50 Hz.</summary>
    Pal,

    /// <summary>525 linii, 60 Hz.</summary>
    Ntsc
}

/// <summary>Wariant układu VIC-II w normie NTSC: 6567R8 (domyślny) albo wcześniejsza rewizja 6567R56A (262 linie, 64 cykle). W PAL nie ma znaczenia.</summary>
public enum C64VicRevision
{
    Default,
    Ntsc6567R56A
}

/// <summary>
/// Podstawowe liczby norm PAL i NTSC komputera C64 (zegar, linie, cykle, TOD, timer KERNAL-a), współdzielone przez maszyny,
/// odtwarzacz PSID i stałe układów. Pełny profil z VIC-II i geometrią to <c>C64RegionProfile</c> w WpfApp4.Emu.Machines.
/// </summary>
public sealed record C64RegionTiming(int ClockHz, int CyclesPerLine, int LinesPerFrame, int TodInputHz, ushort KernalTimerA)
{
    /// <summary>PAL 6569: 985 248 Hz, 63 cykle × 312 linii, TOD 50 Hz.</summary>
    public static C64RegionTiming Pal { get; } = new(985_248, 63, 312, 50, 0x4025);

    /// <summary>NTSC 6567R8: 1 022 727 Hz, 65 cykli × 263 linie, TOD 60 Hz.</summary>
    public static C64RegionTiming Ntsc { get; } = new(1_022_727, 65, 263, 60, 0x4295);

    public int FrameCycles => CyclesPerLine * LinesPerFrame;

    public static C64RegionTiming For(bool ntsc) => ntsc ? Ntsc : Pal;
}
