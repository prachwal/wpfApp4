using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Chips.C64.VicII;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.VicII;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>
/// Jedyne miejsce, które zna różnice PAL/NTSC komputera C64: zegar, TOD, profil czasowy i geometria VIC-II, rozmiar obrazu.
/// Maszyny (cyklowa i legacy), magistrala, UI i testy biorą wartości stąd zamiast własnych warunków <c>region == Pal</c>.
/// </summary>
public sealed class C64RegionProfile
{
    public static C64RegionProfile Pal { get; } = new(TvStandard.Pal, C64RegionTiming.Pal.ClockHz, C64RegionTiming.Pal.TodInputHz, VicIIRegion.Pal, C64SystemClock.Pal,
        C64VicIITimingProfile.Pal6569, C64VicIIBorderGeometry.Pal6569);

    public static C64RegionProfile Ntsc { get; } = new(TvStandard.Ntsc, C64RegionTiming.Ntsc.ClockHz, C64RegionTiming.Ntsc.TodInputHz, VicIIRegion.Ntsc, C64SystemClock.Ntsc,
        C64VicIITimingProfile.Ntsc6567R8, C64VicIIBorderGeometry.Ntsc6567R8);

    /// <summary>NTSC z wcześniejszą rewizją VIC-II 6567R56A (64 cykle, 262 linie, 234 widoczne linie).</summary>
    public static C64RegionProfile NtscR56A { get; } = new(TvStandard.Ntsc, C64RegionTiming.Ntsc.ClockHz, C64RegionTiming.Ntsc.TodInputHz, VicIIRegion.Ntsc, C64SystemClock.Ntsc,
        C64VicIITimingProfile.Ntsc6567R56A, C64VicIIBorderGeometry.Ntsc6567R56A, C64VicRevision.Ntsc6567R56A);

    private C64RegionProfile(TvStandard standard, int clockHz, int todInputHz, VicIIRegion legacyVicRegion, C64SystemClock systemClock,
        C64VicIITimingProfile vicProfile, C64VicIIBorderGeometry borderGeometry, C64VicRevision revision = C64VicRevision.Default)
    {
        Revision = revision;
        Standard = standard;
        ClockHz = clockHz;
        TodInputHz = todInputHz;
        LegacyVicRegion = legacyVicRegion;
        SystemClock = systemClock;
        VicProfile = vicProfile;
        BorderGeometry = borderGeometry;
    }

    public TvStandard Standard { get; }

    /// <summary>Rewizja VIC-II (w PAL zawsze domyślna).</summary>
    public C64VicRevision Revision { get; }

    /// <summary>Zegar CPU, CIA, SID, magnetofonu i napędu 1541 w hercach.</summary>
    public int ClockHz { get; }

    /// <summary>Częstotliwość wejścia TOD obu CIA (zasilanie sieciowe): 50 Hz w PAL, 60 Hz w NTSC.</summary>
    public int TodInputHz { get; }

    public VicIIRegion LegacyVicRegion { get; }

    public C64SystemClock SystemClock { get; }

    public C64VicIITimingProfile VicProfile { get; }

    public C64VicIIBorderGeometry BorderGeometry { get; }

    public int CyclesPerLine => VicProfile.CyclesPerLine;

    public int LinesPerFrame => VicProfile.LinesPerFrame;

    /// <summary>Cykle CPU w jednej klatce obrazu.</summary>
    public int FrameCycles => VicProfile.TotalCyclesPerFrame;

    /// <summary>Szerokość widocznego obrazu w pikselach (taka sama w obu normach).</summary>
    public static int VisibleWidth => C64VicIIFrameRenderer.VisibleWidth;

    /// <summary>Wysokość widocznego obrazu: linie rastra poza pionowym wygaszaniem (PAL 272, NTSC 235).</summary>
    public int VisibleHeight => BorderGeometry.OutputHeight(VicProfile);

    public static C64RegionProfile For(TvStandard standard, C64VicRevision revision = C64VicRevision.Default) => standard switch
    {
        TvStandard.Pal => Pal, // rewizja 6567R56A to układ NTSC: w PAL wybór jest ignorowany
        TvStandard.Ntsc => revision == C64VicRevision.Ntsc6567R56A ? NtscR56A : Ntsc,
        _ => throw new ArgumentOutOfRangeException(nameof(standard))
    };

    /// <summary>Norma wynikająca z wybranego zegara maszyny (PAL 985 248 Hz, NTSC 1 022 727 Hz); null dla innej wartości.</summary>
    public static C64RegionProfile? FromClockHz(long? clockHz) =>
        clockHz == Ntsc.ClockHz ? Ntsc : clockHz == Pal.ClockHz ? Pal : null;

    /// <summary>
    /// Centralny wybór PAL/NTSC: zegar wybrany w panelu wygrywa, potem opcja <c>region</c> z profilu maszyny, a domyślnie PAL.
    /// Gdy użytkownik nie wybrał zegara, <c>CpuClockHz</c> profilu musi zgadzać się z normą.
    /// </summary>
    public static C64RegionProfile Resolve(long? selectedClockHz, string? profileRegion, long profileClockHz, string profileName,
        C64VicRevision revision = C64VicRevision.Default)
    {
        var region = FromClockHz(selectedClockHz) ?? (profileRegion ?? "pal").ToUpperInvariant() switch
        {
            "PAL" => Pal,
            "NTSC" => Ntsc,
            _ => throw new ProfileException($"Profil '{profileName}' ma nieznany region C64 '{profileRegion}'.")
        };
        if (selectedClockHz is null && profileClockHz != region.ClockHz)
            throw new ProfileException($"Profil '{profileName}' region {region.Standard} wymaga CpuClockHz={region.ClockHz}.");
        return For(region.Standard, revision);
    }
}
