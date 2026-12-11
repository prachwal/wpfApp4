using WpfApp4.Emu.Chips.C64.Contracts;

namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Rodzaj odczytu VIC w pierwszej fazie PAL 6569.</summary>
public enum C64VicIIAccessKind
{
    Idle,
    SpritePointer,
    Refresh,
    Graphics,
    Matrix,
    SpriteData,
    Cpu
}

/// <summary>Opis obu faz jednego cyklu rastera VIC.</summary>
public readonly record struct C64VicIIPhasePlan(
    int RasterLine,
    int RasterCycle,
    C64VicIIAccessKind Phi1Kind,
    C64VicIIAccessKind Phi2Kind,
    int? SpriteIndex,
    int? GraphicsColumn,
    ushort Phi1Address,
    ushort? Phi2Address,
    ushort? Phi2ColorRamOffset,
    bool IsBadLine,
    bool BaHigh,
    bool AecHigh,
    int? Phi1SpriteDataByteIndex = null,
    int? Phi2SpriteDataByteIndex = null);

/// <summary>Wynik planowania VIC razem z wynikiem skryptowanego bus hosta.</summary>
/// <param name="Plan">Zaplanowane fazy i poziomy pinów dla tego cyklu.</param>
/// <param name="BusCycle">Surowy wynik hosta dla tego slotu.</param>
/// <param name="CpuAccess">Transfer CPU z fazą rastra; <see langword="null"/>, gdy CPU nie dotknął magistrali.</param>
/// <param name="RegisterWrite">Zapis CPU do okna rejestrów VIC w tej fazie; inaczej <see langword="null"/>.</param>
public readonly record struct C64VicIIPhaseResult(
    C64VicIIPhasePlan Plan,
    C64CycleResult BusCycle,
    C64CpuAccess? CpuAccess = null,
    C64VicIIRegisterWrite? RegisterWrite = null);

/// <summary>Fazowa sekwencja magistrali jednej normalnej linii PAL 6569 bez badline i sprite-data DMA.</summary>
/// <remarks>Cebix line cycles are represented as 1–63; the caller must only use this slice for a normal line.</remarks>
public sealed class C64VicIINormalLineScheduler
{
    public const int CyclesPerLine = 63;
    public const int RasterLinesPerFrame = 312;

    private readonly C64CycleHost _host;
    private readonly byte _bank;
    private readonly ushort _screenMatrixBase;
    private readonly ushort _characterBase;
    private readonly byte _rasterYCounter;
    private readonly byte[] _matrixLine;

    /// <summary>Tworzy scheduler normalnej linii PAL 6569.</summary>
    /// <param name="host">Skryptowany host CPU/VIC używający tej samej pamięci C64.</param>
    /// <param name="bank">Fizyczny bank VIC 0–3.</param>
    /// <param name="screenMatrixBase">Baza ekranu w banku VIC, wielokrotność $0400.</param>
    /// <param name="characterBase">Baza znaków/bitmapy w banku VIC, wielokrotność $0800.</param>
    /// <param name="rasterYCounter">Wiersz znakowy 0–7.</param>
    /// <param name="matrixLine">40 kodów z poprzedniego badline.</param>
    /// <param name="rasterLine">Linia używana do adresów odświeżania, 0–311.</param>
    /// <param name="displayRowActive">Czy fazy G czytają dane znaków; false emuluje idle fetch $3FFF.</param>
    /// <param name="profile">Profil rewizji; domyślnie PAL 6569.</param>
    /// <param name="displayControl">Wartość rejestru <c>$D011</c> wybierająca adres idle; domyślnie tryb standardowy.</param>
    public C64VicIINormalLineScheduler(
        C64CycleHost host,
        byte bank,
        ushort screenMatrixBase,
        ushort characterBase,
        byte rasterYCounter,
        IReadOnlyList<byte> matrixLine,
        int rasterLine = 0,
        bool displayRowActive = true,
        C64VicIITimingProfile? profile = null,
        byte displayControl = 0)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(matrixLine);
        if (bank > 3)
            throw new ArgumentOutOfRangeException(nameof(bank));
        if (screenMatrixBase > 0x3C00 || (screenMatrixBase & 0x03FF) != 0)
            throw new ArgumentOutOfRangeException(nameof(screenMatrixBase));
        if (characterBase > 0x3800 || (characterBase & 0x07FF) != 0)
            throw new ArgumentOutOfRangeException(nameof(characterBase));
        if (rasterYCounter > 7)
            throw new ArgumentOutOfRangeException(nameof(rasterYCounter));
        if (matrixLine.Count != 40)
            throw new ArgumentException("A VIC text row requires exactly 40 matrix codes.", nameof(matrixLine));
        if (rasterLine is < 0 or >= RasterLinesPerFrame)
            throw new ArgumentOutOfRangeException(nameof(rasterLine));

        _host = host;
        _bank = bank;
        _screenMatrixBase = screenMatrixBase;
        _characterBase = characterBase;
        _rasterYCounter = rasterYCounter;
        _matrixLine = matrixLine.ToArray();
        Profile = profile ?? C64VicIITimingProfile.Pal6569;
        if (Profile.CyclesPerLine != CyclesPerLine || Profile.LinesPerFrame != RasterLinesPerFrame)
            throw new ArgumentException("The supplied profile does not match the PAL 6569 geometry of this slice.", nameof(profile));
        RasterLine = rasterLine;
        DisplayRowActive = displayRowActive;
        DisplayControl = displayControl;
    }

    /// <summary>Profil rewizji definiujący rozmieszczenie slotów phi1 tej linii.</summary>
    public C64VicIITimingProfile Profile { get; }

    /// <summary>Wartość rejestru <c>$D011</c> wybierająca adres idle.</summary>
    public byte DisplayControl { get; }

    /// <summary>Aktualna pozycja w rastrze.</summary>
    public C64VicIISlot Slot => new(RasterLine, RasterCycle);

    /// <summary>Raster line for this line slice.</summary>
    public int RasterLine { get; }

    /// <summary>Next 1-based cycle within the line; becomes 64 after the final cycle.</summary>
    public int RasterCycle { get; private set; } = 1;

    /// <summary>Whether G-access slots read characters rather than the idle address.</summary>
    public bool DisplayRowActive { get; }

    /// <summary>Whether all 63 cycles of this normal-line slice have been emitted.</summary>
    public bool IsComplete => RasterCycle == CyclesPerLine + 1;

    /// <summary>Executes one PAL 6569 normal-line cycle and advances the scripted host.</summary>
    public C64VicIIPhaseResult Tick()
    {
        if (IsComplete)
            throw new InvalidOperationException("The PAL 6569 normal-line slice already emitted all 63 cycles.");

        (C64VicIIAccessKind kind, int? sprite, int? column, ushort address) = PlanPhi1(RasterCycle);
        var plan = new C64VicIIPhasePlan(
            RasterLine,
            RasterCycle,
            kind,
            C64VicIIAccessKind.Cpu,
            sprite,
            column,
            address,
            Phi2Address: null,
            Phi2ColorRamOffset: null,
            IsBadLine: false,
            BaHigh: true,
            AecHigh: true);
        C64CycleResult bus = _host.Tick(new C64CycleSlot(
            RdyHigh: true,
            AecHigh: true,
            VicPhi1Fetch: new C64VicFetch(_bank, address)));
        C64CpuAccess? cpuAccess = bus.CpuTransfer is { } transfer
            ? new C64CpuAccess(RasterLine, RasterCycle, C64BusPhase.Phi2, transfer)
            : null;

        RasterCycle++;
        return new C64VicIIPhaseResult(plan, bus, cpuAccess);
    }

    private (C64VicIIAccessKind Kind, int? Sprite, int? Column, ushort Address) PlanPhi1(int cycle)
    {
        (C64VicIIAccessKind kind, int? sprite, int? column, ushort address) =
            C64VicIIPhi1Planner.PlanPhi1(Profile, RasterLine, cycle, _screenMatrixBase, DisplayControl);
        if (kind != C64VicIIAccessKind.Idle || column is null)
            return (kind, sprite, column, address);

        return DisplayRowActive
            ? (C64VicIIAccessKind.Graphics, null, column,
                C64VicIIPhi1Planner.GraphicsAddress(_characterBase, _matrixLine[column.Value], _rasterYCounter))
            : (C64VicIIAccessKind.Idle, null, column, C64VicIIPhi1Planner.IdleAddressFor(DisplayControl));
    }
}
