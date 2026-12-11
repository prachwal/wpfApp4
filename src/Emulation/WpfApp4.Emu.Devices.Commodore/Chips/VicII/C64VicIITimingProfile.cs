namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Pozycja w rastrze: linia i numer cyklu w linii.</summary>
/// <param name="RasterLine">Numer linii rastra, 0-based.</param>
/// <param name="RasterCycle">Numer cyklu w linii, 1-based, zgodnie z konwencją profilu.</param>
public readonly record struct C64VicIISlot(int RasterLine, int RasterCycle);

/// <summary>Niemutowalna konfiguracja jednej konkretnej rewizji VIC-II.</summary>
/// <remarks>
/// Profil opisuje wyłącznie zachowania niezależnie potwierdzone dla danej rewizji.
/// Brakujące timingi nie są dziedziczone z innego układu: nowa rewizja wymaga własnego,
/// zwalidowanego profilu. Profil nie może powstać z samych stałych liczby cykli i linii,
/// dlatego <see cref="Id"/> wiąże go z manifestem zakresu w `profiles.json`.
/// </remarks>
public sealed class C64VicIITimingProfile
{
    private static readonly int[] DefaultSpritePointerCycles = [58, 60, 62, 1, 3, 5, 7, 9];

    /// <summary>Rewizja, dla której profil slotów jest niezależnie potwierdzony.</summary>
    public const string Pal6569Id = "mos6569-pal";
    public const string Ntsc6567R8Id = "mos6567r8-ntsc";
    public const string Ntsc6567R56AId = "mos6567r56a-ntsc";

    /// <summary>Profil MOS 6569 PAL: 63 cykle na linię i 312 linii w klatce.</summary>
    public static C64VicIITimingProfile Pal6569 { get; } = new(
        id: Pal6569Id,
        chip: "MOS 6569",
        board: "C64 PAL, Assy 250407 and compatible boards",
        clock: "PAL system clock derived from 17.734472 MHz",
        cyclesPerLine: 63,
        linesPerFrame: 312,
        refreshFirstCycle: 11,
        refreshLastCycle: 15,
        graphicsFirstCycle: 16,
        graphicsLastCycle: 55,
        badLineFirstLine: 0x30,
        badLineLastLine: 0xF7,
        denLatchLine: 0x30,
        denMask: 0x10,
        badLineSampleCycle: 14,
        cycle58Sample: 58,
        supportsBadLine: true,
        supportsSpriteDma: true);

    /// <summary>Profil MOS 6567R8 NTSC: 65 cykli na linię, 263 linie w klatce.</summary>
    public static C64VicIITimingProfile Ntsc6567R8 { get; } = new(
        id: Ntsc6567R8Id, chip: "MOS 6567R8", board: "C64 NTSC",
        clock: "NTSC system clock 1,022,727 Hz", cyclesPerLine: 65, linesPerFrame: 263,
        refreshFirstCycle: 11, refreshLastCycle: 15, graphicsFirstCycle: 16, graphicsLastCycle: 55,
        badLineFirstLine: 0x30, badLineLastLine: 0xF7, denLatchLine: 0x30, denMask: 0x10,
        badLineSampleCycle: 14, cycle58Sample: 58, supportsBadLine: true, supportsSpriteDma: true,
        spritePointerCycles: [59, 61, 63, 65, 2, 4, 6, 8]);

    /// <summary>Profil MOS 6567R56A NTSC: 64 cykli na linię, 262 linie w klatce.</summary>
    public static C64VicIITimingProfile Ntsc6567R56A { get; } = new(
        id: Ntsc6567R56AId, chip: "MOS 6567R56A", board: "C64 NTSC (early revision)",
        clock: "NTSC system clock 1,022,727 Hz", cyclesPerLine: 64, linesPerFrame: 262,
        refreshFirstCycle: 11, refreshLastCycle: 15, graphicsFirstCycle: 16, graphicsLastCycle: 55,
        badLineFirstLine: 0x30, badLineLastLine: 0xF7, denLatchLine: 0x30, denMask: 0x10,
        badLineSampleCycle: 14, cycle58Sample: 58, supportsBadLine: true, supportsSpriteDma: true,
        spritePointerCycles: [59, 61, 63, 1, 3, 5, 7, 9]);

    /// <summary>Tworzy zwalidowany profil jednej rewizji VIC-II.</summary>
    /// <exception cref="ArgumentException">Zakresy slotów są niespójne albo wychodzą poza linię.</exception>
    public C64VicIITimingProfile(
        string id,
        string chip,
        string board,
        string clock,
        int cyclesPerLine,
        int linesPerFrame,
        int refreshFirstCycle,
        int refreshLastCycle,
        int graphicsFirstCycle,
        int graphicsLastCycle,
        int badLineFirstLine,
        int badLineLastLine,
        int denLatchLine,
        byte denMask,
        int badLineSampleCycle,
        int cycle58Sample,
        bool supportsBadLine,
        bool supportsSpriteDma,
        int[]? spritePointerCycles = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(chip);
        ArgumentException.ThrowIfNullOrWhiteSpace(board);
        ArgumentException.ThrowIfNullOrWhiteSpace(clock);
        if (cyclesPerLine <= 0)
            throw new ArgumentException("Cycles per line must be positive.", nameof(cyclesPerLine));
        if (linesPerFrame <= 0)
            throw new ArgumentException("Lines per frame must be positive.", nameof(linesPerFrame));
        if (refreshFirstCycle <= 0 || refreshLastCycle >= cyclesPerLine || refreshFirstCycle > refreshLastCycle)
            throw new ArgumentException("Refresh slot must be a non-empty range inside the line.", nameof(refreshFirstCycle));
        if (graphicsFirstCycle <= refreshLastCycle || graphicsLastCycle >= cyclesPerLine || graphicsFirstCycle > graphicsLastCycle)
            throw new ArgumentException("Graphics slot must follow refresh and stay inside the line.", nameof(graphicsFirstCycle));
        if (badLineFirstLine < 0 || badLineLastLine >= linesPerFrame || badLineFirstLine > badLineLastLine)
            throw new ArgumentException("Bad Line range must stay inside the frame.", nameof(badLineFirstLine));
        if (denLatchLine < 0 || denLatchLine >= linesPerFrame)
            throw new ArgumentException("DEN latch line must stay inside the frame.", nameof(denLatchLine));
        if (denMask == 0)
            throw new ArgumentException("DEN mask must be non-zero.", nameof(denMask));
        if (badLineSampleCycle < 1 || badLineSampleCycle > cyclesPerLine)
            throw new ArgumentException("Cycle-14 style sample must be a 1-based cycle inside the line.", nameof(badLineSampleCycle));
        if (cycle58Sample < 1 || cycle58Sample > cyclesPerLine)
            throw new ArgumentException("Late sample must be a 1-based cycle inside the line.", nameof(cycle58Sample));
        int[] pointerCycles = spritePointerCycles ?? DefaultSpritePointerCycles;
        if (pointerCycles.Length != 8 || pointerCycles.Any(cycle => cycle < 1 || cycle > cyclesPerLine))
            throw new ArgumentException("Sprite pointer cycles must contain eight in-line cycle positions.", nameof(spritePointerCycles));

        Id = id;
        Chip = chip;
        Board = board;
        Clock = clock;
        CyclesPerLine = cyclesPerLine;
        LinesPerFrame = linesPerFrame;
        RefreshFirstCycle = refreshFirstCycle;
        RefreshLastCycle = refreshLastCycle;
        GraphicsFirstCycle = graphicsFirstCycle;
        GraphicsLastCycle = graphicsLastCycle;
        BadLineFirstLine = badLineFirstLine;
        BadLineLastLine = badLineLastLine;
        DenLatchLine = denLatchLine;
        DenMask = denMask;
        BadLineSampleCycle = badLineSampleCycle;
        Cycle58Sample = cycle58Sample;
        SupportsBadLine = supportsBadLine;
        SupportsSpriteDma = supportsSpriteDma;
        _spritePointerCycles = pointerCycles.ToArray();
    }

    /// <summary>Identyfikator rewizji zgodny z manifestem zakresu `profiles.json`.</summary>
    public string Id { get; }

    /// <summary>Nazwa układu, np. `MOS 6569`.</summary>
    public string Chip { get; }

    /// <summary>Płyta i konfiguracja zegara, dla których profil obowiązuje.</summary>
    public string Board { get; }

    /// <summary>Opis zegara systemowego, z którego wyprowadzane są cykle.</summary>
    public string Clock { get; }

    /// <summary>Liczba cykli w linii rastra.</summary>
    public int CyclesPerLine { get; }

    /// <summary>Liczba linii w klatce.</summary>
    public int LinesPerFrame { get; }

    /// <summary>Pierwszy cykl slotu odświeżania.</summary>
    public int RefreshFirstCycle { get; }

    /// <summary>Ostatni cykl slotu odświeżania.</summary>
    public int RefreshLastCycle { get; }

    /// <summary>Pierwszy cykl slotów grafiki lub idle.</summary>
    public int GraphicsFirstCycle { get; }

    /// <summary>Ostatni cykl slotów grafiki lub idle.</summary>
    public int GraphicsLastCycle { get; }

    /// <summary>Pierwsza linia, w której Bad Line Condition jest w ogóle możliwa.</summary>
    public int BadLineFirstLine { get; }

    /// <summary>Ostatnia linia, w której Bad Line Condition jest w ogóle możliwa.</summary>
    public int BadLineLastLine { get; }

    /// <summary>Linia, w której zatrzaskiwany jest DEN.</summary>
    public int DenLatchLine { get; }

    /// <summary>Maska bitu DEN w rejestrze `$D011`.</summary>
    public byte DenMask { get; }

    /// <summary>Cykl, w którym próbkowana jest Bad Line Condition i resetowany RC.</summary>
    public int BadLineSampleCycle { get; }

    /// <summary>Cykl kończącego próbkowania display state i VCBASE.</summary>
    public int Cycle58Sample { get; }

    /// <summary>Czy badline i sekwencja c-access są niezależnie potwierdzone dla tej rewizji.</summary>
    public bool SupportsBadLine { get; }

    /// <summary>Czy sprite DMA jest niezależnie potwierdzony dla tej rewizji.</summary>
    public bool SupportsSpriteDma { get; }

    private readonly int[] _spritePointerCycles;

    /// <summary>Liczba cykli w pełnej klatce.</summary>
    public int TotalCyclesPerFrame => CyclesPerLine * LinesPerFrame;

    /// <summary>Cykl p-access dla wskazanego sprite’a.</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <returns>Numer cyklu w linii, 1-based.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Indeks sprite’a jest spoza zakresu 0–7.</exception>
    public int SpritePointerCycle(int sprite) => sprite is >= 0 and <= 7
        ? _spritePointerCycles[sprite]
        : throw new ArgumentOutOfRangeException(nameof(sprite), sprite, "Sprite index must be between 0 and 7.");

    /// <summary>Sprawdza, czy cykl jest slotem p-access i które sprite’y go używają.</summary>
    /// <param name="cycle">Numer cyklu w linii, 1-based.</param>
    /// <returns>Indeks sprite’a albo <see langword="null"/>, gdy cykl nie jest slotem p-access.</returns>
    public int? SpritePointerOwner(int cycle)
    {
        for (var sprite = 0; sprite < _spritePointerCycles.Length; sprite++)
        {
            if (_spritePointerCycles[sprite] == cycle)
                return sprite;
        }

        return null;
    }

    /// <summary>Sprawdza, czy cykl należy do slotu odświeżania.</summary>
    public bool IsRefreshCycle(int cycle) => cycle >= RefreshFirstCycle && cycle <= RefreshLastCycle;

    /// <summary>Sprawdza, czy cykl należy do slotu grafiki lub idle.</summary>
    public bool IsGraphicsCycle(int cycle) => cycle >= GraphicsFirstCycle && cycle <= GraphicsLastCycle;

    /// <summary>Kolumna matrix odpowiadająca cyklowi grafiki.</summary>
    /// <param name="cycle">Numer cyklu w linii, 1-based.</param>
    /// <returns>Kolumna 0–39.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Cykl nie jest slotem grafiki.</exception>
    public int GraphicsColumn(int cycle) => IsGraphicsCycle(cycle)
        ? cycle - GraphicsFirstCycle
        : throw new ArgumentOutOfRangeException(nameof(cycle), cycle, "Cycle is not a graphics slot.");

    /// <summary>Adres odświeżania dla cyklu, liczony formułą niezależną od CPU.</summary>
    /// <param name="rasterLine">Numer linii rastra.</param>
    /// <param name="cycle">Numer cyklu w linii, 1-based.</param>
    public ushort RefreshAddress(int rasterLine, int cycle) =>
        (ushort)(0x3F00 | (byte)(0xFF - (rasterLine * (RefreshLastCycle - RefreshFirstCycle + 1) + cycle - RefreshFirstCycle)));

    /// <summary>Czy linia spełnia sam warunek zakresu i yscroll, bez DEN latch.</summary>
    /// <param name="rasterLine">Numer linii rastra.</param>
    /// <param name="displayControl">Wartość rejestru `$D011`.</param>
    public bool IsBadLineCandidate(int rasterLine, byte displayControl) =>
        rasterLine >= BadLineFirstLine
        && rasterLine <= BadLineLastLine
        && (rasterLine & 0x07) == (displayControl & 0x07);

    /// <summary>Przechodzi do następnego slotu, zawijając linię i klatkę zgodnie z profilem.</summary>
    /// <param name="slot">Bieżący slot rastra.</param>
    /// <returns>Następny slot rastra po rolloverze.</returns>
    public C64VicIISlot Advance(C64VicIISlot slot) => slot.RasterCycle >= CyclesPerLine
        ? new C64VicIISlot((slot.RasterLine + 1) % LinesPerFrame, 1)
        : slot with { RasterCycle = slot.RasterCycle + 1 };
}

/// <summary>Wspólne planowanie slotu phi1 dla profili VIC-II.</summary>
/// <remarks>
/// Ten typ usuwa duplikację między schedulerami: kolejność p-access, refresh i grafiki
/// pochodzi z profilu, a schedulery dostarczają wyłącznie stan, którym dysponują.
/// Jest publiczny, aby fixture’y i narzędzia mogły sprawdzać rozmieszczenie slotów
/// niezależnie od produkcyjnego schedulera.
/// </remarks>
public static class C64VicIIPhi1Planner
{
    /// <summary>Adres odczytu, gdy VIC nie pobiera danych grafiki.</summary>
    public const ushort IdleAddress = 0x3FFF;

    /// <summary>Adres odczytu w trybie rozszerzonym, gdy sekwencer jest w stanie idle.</summary>
    public const ushort ExtendedIdleAddress = 0x39FF;

    /// <summary>Bit ECM w rejestrze <c>$D011</c>, który wybiera rozszerzony adres idle.</summary>
    public const byte EcmMask = 0x40;

    /// <summary>Wybiera adres odczytu dla fazy bez danych grafiki.</summary>
    /// <param name="displayControl">Wartość rejestru <c>$D011</c>.</param>
    /// <returns><see cref="ExtendedIdleAddress"/> przy ustawionym ECM, inaczej <see cref="IdleAddress"/>.</returns>
    /// <remarks>
    /// Artykuł podaje ten warunek w opisie stanu idle, ale w treści wymienia rejestr
    /// <c>$d016</c>; jego własna tabela rejestrów umieszcza ECM w <c>$d011</c>, i tak też
    /// jest na schemacie blokowym. Używamy <c>$D011</c> bit 6, bo to jest zgodne z tabelą.
    /// </remarks>
    public static ushort IdleAddressFor(byte displayControl) =>
        (displayControl & EcmMask) != 0 ? ExtendedIdleAddress : IdleAddress;

    /// <summary>Bazuje ekranu i znaków wyliczone z rejestru <c>$D018</c>.</summary>
    /// <param name="memoryPointers">Wartość rejestru <c>$D018</c>.</param>
    /// <returns>Baza matrix i baza znaków/bitmapy, względem banku VIC.</returns>
    /// <remarks>
    /// Bity 4–7 wybierają bazę ekranu w krokach 1 KiB, bity 1–3 bazę znaków w krokach 2 KiB.
    /// Podział na bity, a nie gotowe stałe, jest tym, co umożliwia FLI.
    /// </remarks>
    public static (ushort MatrixBase, ushort CharacterBase) BasesFromMemoryPointers(byte memoryPointers) =>
        ((ushort)((memoryPointers & 0xF0) << 6), (ushort)((memoryPointers & 0x0E) << 10));

    /// <summary>Wybiera rodzaj i adres slotu phi1 dla jednego cyklu.</summary>
    /// <param name="profile">Profil rewizji definiujący rozmieszczenie slotów.</param>
    /// <param name="rasterLine">Numer linii rastra.</param>
    /// <param name="cycle">Numer cyklu w linii, 1-based.</param>
    /// <param name="screenMatrixBase">Baza screen matrix w banku VIC.</param>
    /// <param name="displayControl">Wartość rejestru <c>$D011</c> wybierająca adres idle.</param>
    /// <returns>Rodzaj slotu, opcjonalny sprite i kolumna oraz adres odczytu.</returns>
    public static (C64VicIIAccessKind Kind, int? Sprite, int? Column, ushort Address) PlanPhi1(
        C64VicIITimingProfile profile,
        int rasterLine,
        int cycle,
        ushort screenMatrixBase,
        byte displayControl = 0)
    {
        if (profile.SpritePointerOwner(cycle) is { } sprite)
            return (C64VicIIAccessKind.SpritePointer, sprite, null, (ushort)(screenMatrixBase + 0x03F8 + sprite));

        if (profile.IsRefreshCycle(cycle))
            return (C64VicIIAccessKind.Refresh, null, null, profile.RefreshAddress(rasterLine, cycle));

        ushort idle = IdleAddressFor(displayControl);
        if (profile.IsGraphicsCycle(cycle))
            return (C64VicIIAccessKind.Idle, null, profile.GraphicsColumn(cycle), idle);

        return (C64VicIIAccessKind.Idle, null, null, idle);
    }

    /// <summary>Adres odczytu grafiki dla kodu matrix i wiersza znakowego.</summary>
    /// <param name="characterBase">Baza znaków lub bitmapy w banku VIC.</param>
    /// <param name="matrixCode">Kod pobrany do linii matrix.</param>
    /// <param name="rasterYCounter">Wiersz znakowy 0–7.</param>
    /// <remarks>
    /// Skrót dla trybu standardowego tekstu, używany przez schedulery, które nie znają trybu.
    /// Pełne adresowanie wszystkich ośmiu trybów, w tym bity 9 i 10 zerowane przez ECM oraz
    /// adresy bitmapowe liczone z <c>VC</c>, należy do
    /// <see cref="C64VicIIAddressGenerator.GraphicsAddress"/>.
    /// </remarks>
    public static ushort GraphicsAddress(ushort characterBase, byte matrixCode, byte rasterYCounter) =>
        C64VicIIAddressGenerator.GraphicsAddress(
            C64VicIIMode.StandardText,
            characterBase,
            videoCounter: 0,
            rasterYCounter,
            matrixCode);
}
