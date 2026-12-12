namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// Region timing of the NES/Famicom board: master clock and the dividers of CPU and PPU,
/// frame layout, the CPU-to-bus access phases in master clocks (from the start of a CPU cycle) and which APU rate tables apply
/// (<see cref="PalApuTables"/>: the 2A07 tables for the PAL clock; the Dendy clone of stage 3 runs the PAL clock with the 2A03 tables).
/// Values follow nesdev wiki ("Cycle reference", "PPU frame timing").
/// </summary>
public sealed record NesRegionTiming(
    long MasterClockHz,
    int CpuDivisor,
    int PpuDivisor,
    int Scanlines,
    int PreRenderLine,
    int VblankLine,
    bool OddFrameDotSkip,
    int WarmupCpuCycles,
    int ReadPhase,
    int WritePhase,
    bool PalApuTables)
{
    /// <summary>
    /// NTSC: 21.477272 MHz master clock, CPU /12, PPU /4, 262 lines. ReadPhase 9 and WritePhase 11 (master clocks after the
    /// start of the CPU cycle) were tuned with ppu_vbl_nmi and vbl_nmi_timing: a register access sees the PPU after the dots
    /// at 0, 4 and 8 clocks of its cycle (three dots); the write sees the same dots, two clocks later.
    /// </summary>
    public static readonly NesRegionTiming Ntsc = new(
        MasterClockHz: 21_477_272,
        CpuDivisor: 12,
        PpuDivisor: 4,
        Scanlines: 262,
        PreRenderLine: 261,
        VblankLine: 241,
        OddFrameDotSkip: true,
        WarmupCpuCycles: 29_658,
        ReadPhase: 9,
        WritePhase: 11,
        PalApuTables: false);

    /// <summary>
    /// PAL: 26.601712 MHz master clock, CPU /16, PPU /5, 312 lines, no odd frame skip.
    /// Phases scaled from NTSC (9/12 and 11/12 of 16 clocks, rounded); there is no PAL test ROM in the suite to tune them.
    /// </summary>
    public static readonly NesRegionTiming Pal = new(
        MasterClockHz: 26_601_712,
        CpuDivisor: 16,
        PpuDivisor: 5,
        Scanlines: 312,
        PreRenderLine: 311,
        VblankLine: 241,
        OddFrameDotSkip: false,
        WarmupCpuCycles: 33_132,
        ReadPhase: 12,
        WritePhase: 15,
        PalApuTables: true);

    /// <summary>CPU clock in Hz, rounded to the nearest integer.</summary>
    public int CpuClockHz => (int)Math.Round(MasterClockHz / (double)CpuDivisor);

    /// <summary>Dots (PPU cycles) per frame, before the odd frame skip.</summary>
    public int DotsPerFrame => 341 * Scanlines;

    /// <summary>Master clocks per frame.</summary>
    public long MasterClocksPerFrame => (long)DotsPerFrame * PpuDivisor;
}
