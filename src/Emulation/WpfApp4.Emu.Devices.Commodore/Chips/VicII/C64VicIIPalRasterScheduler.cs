using WpfApp4.Emu.Chips.C64.Contracts;

namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>PAL 6569 raster/badline scheduler with fixed-register sprite DMA timing.</summary>
/// <remarks>Only scripted D011 changes before the cycle-14 sample are supported; later mid-line transitions and revision-specific timing remain unsupported.</remarks>
public sealed class C64VicIIPalRasterScheduler
{
    public const int CyclesPerLine = 63;
    public const int LinesPerFrame = 312;
    private const byte ScrollMask = 0x07;

    private readonly C64CycleHost _host;
    private byte _bank;
    private readonly ushort _screenMatrixBase;
    private readonly ushort _characterBase;
    private readonly C64VicIIRegisters? _registers;
    private readonly bool _dynamicBases;
    private readonly byte[] _spriteYCoordinates;
    private readonly byte[] _spritePointers = new byte[8];
    private readonly byte[] _spriteMemoryCounters = new byte[8];
    private readonly byte[] _spriteMemoryCounterBases = new byte[8];
    private readonly bool[] _spriteDmaActive = new bool[8];
    private readonly bool[] _spriteAdvanceLine = new bool[8];
    private readonly bool[] _spriteDisplay = new bool[8];
    private readonly bool[] _spriteCrunchPending = new bool[8];
    private readonly bool[] _spriteCrunchApplied = new bool[8];
    private readonly uint[] _spriteFetchedRows = new uint[8];
    private byte _spriteYExpansionObserved;
    private readonly byte[] _matrixLine = new byte[40];
    private readonly byte[] _colorLine = new byte[40];
    private readonly byte[] _graphicsLine = new byte[C64VicIIAddressGenerator.TextLineAddresses];
    private readonly byte _spriteEnableMask;
    private readonly byte _spriteYExpansionMask;
    private ushort _videoCounterBase;
    private ushort _videoCounter;
    private int _videoMatrixLineIndex;
    private byte _rasterCharacterCounter;
    private bool _denLatched;
    private bool _displayState;
    private bool _matrixDmaActive;
    private bool _sampledBadLineCondition;
    private bool _rasterIrqFiredThisLine;
    private int _previousRasterCompareLine = -1;
    private int _cAccessFirstCycle;
    private int _invalidCSamples;
    private C64VicIIBadLineSchedule? _lateSchedule;
    private bool _baHigh = true;
    private bool _previousBaHigh = true;
    private bool _aecHigh = true;
    private bool _previousAecHigh = true;
    private byte _d011;
    private byte _d016;

    /// <summary>Creates a PAL scheduler with explicit line state and optionally seeded sprite registers.</summary>
    /// <remarks>Sprite register values are fixed for this scheduler instance; CPU-visible D015/D017 writes are not connected.</remarks>
    /// <param name="profile">Revision profile defining slot placement; PAL 6569 by default.</param>
    public C64VicIIPalRasterScheduler(
        C64CycleHost host,
        byte bank,
        ushort screenMatrixBase,
        ushort characterBase,
        byte d011 = 0x1B,
        byte d016 = 0x08,
        int rasterLine = 0,
        bool denLatched = false,
        ushort videoCounterBase = 0,
        byte rasterCharacterCounter = 0,
        byte spriteEnableMask = 0,
        IReadOnlyList<byte>? spriteYCoordinates = null,
        byte spriteYExpansionMask = 0,
        bool displayState = false,
        C64VicIITimingProfile? profile = null,
        int rasterCycle = 1,
        C64VicIIBadLineState? badLineState = null,
        C64VicIIRegisters? registers = null,
        bool dynamicBases = false)
    {
        ArgumentNullException.ThrowIfNull(host);
        Profile = profile ?? C64VicIITimingProfile.Pal6569;
        if (!Profile.SupportsBadLine)
            throw new NotSupportedException("This scheduler requires a profile with independently confirmed badline behaviour.");
        if (!Profile.SupportsSpriteDma && (spriteEnableMask != 0 || spriteYCoordinates is not null || spriteYExpansionMask != 0))
            throw new NotSupportedException("Sprite registers cannot be seeded for a profile without confirmed sprite DMA.");
        if (bank > 3)
            throw new ArgumentOutOfRangeException(nameof(bank));
        if (screenMatrixBase > 0x3C00 || (screenMatrixBase & 0x03FF) != 0)
            throw new ArgumentOutOfRangeException(nameof(screenMatrixBase));
        if (characterBase > 0x3800 || (characterBase & 0x07FF) != 0)
            throw new ArgumentOutOfRangeException(nameof(characterBase));
        if (rasterLine < 0 || rasterLine >= Profile.LinesPerFrame)
            throw new ArgumentOutOfRangeException(nameof(rasterLine));
        if (rasterCycle < 1 || rasterCycle > Profile.CyclesPerLine)
            throw new ArgumentOutOfRangeException(nameof(rasterCycle));
        if (videoCounterBase > 0x03FF)
            throw new ArgumentOutOfRangeException(nameof(videoCounterBase));
        if (rasterCharacterCounter > 7)
            throw new ArgumentOutOfRangeException(nameof(rasterCharacterCounter));
        if (spriteYCoordinates is not null && spriteYCoordinates.Count != 8)
            throw new ArgumentException("Sprite Y register state must contain exactly eight values.", nameof(spriteYCoordinates));

        _host = host;
        _bank = bank;
        _screenMatrixBase = screenMatrixBase;
        _characterBase = characterBase;
        _registers = registers;
        if (_registers is not null)
            _registers.CyclesPerLine = Profile.CyclesPerLine;
        _dynamicBases = dynamicBases && registers is not null;
        // Seeded from the constructor state so the first cycle does not look like a change.
        _previousRasterCompareLine = _registers?.RasterCompareLine ?? -1;
        _spriteYCoordinates = spriteYCoordinates?.ToArray() ?? new byte[8];
        _spriteEnableMask = spriteEnableMask;
        _spriteYExpansionMask = spriteYExpansionMask;
        _d011 = d011;
        _d016 = d016;
        RasterLine = rasterLine;
        RasterCycle = rasterCycle;
        _denLatched = denLatched;
        _videoCounterBase = videoCounterBase;
        _videoCounter = videoCounterBase;
        _rasterCharacterCounter = rasterCharacterCounter;
        _displayState = displayState;

        if (badLineState is { } restored)
        {
            if (restored.RasterLine != rasterLine || restored.RasterCycle != rasterCycle)
                throw new ArgumentException(
                    "The restored Bad Line snapshot must match the raster line and cycle of this scheduler.",
                    nameof(badLineState));
            _sampledBadLineCondition = restored.SampledBadLineCondition;
            _denLatched = restored.DenLatched;
            _displayState = restored.DisplayState;
            _matrixDmaActive = restored.MatrixDmaActive;
            _cAccessFirstCycle = restored.CAccessFirstCycle;
            _videoCounter = restored.VideoCounter;
            _videoCounterBase = restored.VideoCounterBase;
            _rasterCharacterCounter = restored.RasterCharacterCounter;
            _videoMatrixLineIndex = restored.VideoMatrixLineIndex;
            _baHigh = restored.BaHigh;
            _previousBaHigh = restored.PreviousBaHigh;
            _aecHigh = restored.AecHigh;
            _previousAecHigh = restored.PreviousAecHigh;
        }
    }

    /// <summary>Current 0–311 PAL raster line.</summary>
    public int RasterLine { get; private set; }

    /// <summary>Next 1-based 6569 cycle in the current raster line.</summary>
    public int RasterCycle { get; private set; } = 1;

    /// <summary>Revision profile that defines the slot placement and confirmed lifecycle events.</summary>
    public C64VicIITimingProfile Profile { get; }

    /// <summary>Bank VIC-II 0–3 używany przez wszystkie odczyty tego schedulera.</summary>
    /// <remarks>
    /// Zmieniany z zewnątrz, gdy zmieniają się piny portu A CIA2. Gorąca ścieżka <c>Tick</c> czyta
    /// pole <c>_bank</c> bezpośrednio, więc sam dostęp do właściwości nie alokuje ani nie kosztuje więcej.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">Wartość jest większa niż 3.</exception>
    public byte Bank
    {
        get => _bank;
        set
        {
            if (value > 3)
                throw new ArgumentOutOfRangeException(nameof(value));
            _bank = value;
        }
    }

    /// <summary>Current position in the raster, as a profile slot.</summary>
    public C64VicIISlot Slot => new(RasterLine, RasterCycle);

    /// <summary>Current D011 value used by the line-start badline predicate.</summary>
    public byte DisplayControl => _registers?.DisplayControl ?? _d011;

    /// <summary>Current D016 value: XSCROLL, CSEL, RES and the MCM bit.</summary>
    public byte Control2 => _registers?.Control2 ?? _d016;

    /// <summary>Graphics mode selected by the ECM and BMM bits of <c>$D011</c> plus the MCM bit of <c>$D016</c>.</summary>
    /// <remarks>
    /// The mode decides the g-access address: text modes take the character code from the video matrix
    /// line, while the bitmap modes build the address from <c>VC</c>. Without it the scheduler can only
    /// fetch character generator data, which is why a bitmap screen render needs this property.
    /// </remarks>
    public C64VicIIMode Mode => C64VicIIAddressGenerator.SelectMode(DisplayControl, Control2);

    /// <summary>Forty graphics bytes fetched in the g-accesses of the current line, indexed by column.</summary>
    /// <remarks>
    /// The bytes are the ones that actually crossed the bus in this line's phi1 g-accesses, so a caller
    /// can render the line without re-deriving the slot plan. The buffer is cleared at the start of each
    /// line, and it only holds display-state fetches: in idle state the article reads the graphics from
    /// <c>$3FFF</c> and zeroes the c-data, which is a separate path that is not wired here.
    /// </remarks>
    public ReadOnlyMemory<byte> GraphicsLine => _graphicsLine;

    /// <summary>CPU-visible register file wired to the $D000-$D3FF window, or null when only scripted values are used.</summary>
    public C64VicIIRegisters? Registers => _registers;

    /// <summary>Matrix base actually used by fetches.</summary>
    /// <remarks>
    /// With <c>dynamicBases</c> enabled the base comes from <c>$D018</c> at the moment of the
    /// fetch, which is what makes FLI possible: the program switches the base inside a line.
    /// Otherwise the constructor value is used, so wired-register tests keep their addresses.
    /// </remarks>
    public ushort MatrixBase => _dynamicBases
        ? C64VicIIPhi1Planner.BasesFromMemoryPointers(_registers!.MemoryPointers).MatrixBase
        : _screenMatrixBase;

    /// <summary>Character and bitmap base actually used by fetches; see <see cref="MatrixBase"/>.</summary>
    public ushort CharacterBase => _dynamicBases
        ? C64VicIIPhi1Planner.BasesFromMemoryPointers(_registers!.MemoryPointers).CharacterBase
        : _characterBase;

    /// <summary>Whether DEN was observed during raster line $30.</summary>
    public bool DenLatched => _denLatched;

    /// <summary>Linia wybrana do przerwania rastrowego, czyli `$D012` plus bit 7 `$D011`.</summary>
    /// <remarks>
    /// Bez pliku rejestrów nie ma czego porównywać, więc wartość wynosi wtedy zero i żadne
    /// przerwanie rastrowe nie jest podnoszone. Składanie obu rejestrów należy do pliku rejestrów,
    /// żeby bit 8 porównania miał jedną implementację.
    /// </remarks>
    public int RasterCompareLine => _registers?.RasterCompareLine ?? 0;

    /// <summary>Zgłasza zbocze lightpena z pozycją wiązki i zatrzaskuje ją, najwyżej raz na klatkę.</summary>
    /// <param name="x">Pozycja X licznika rastra, 0–511.</param>
    /// <param name="y">Pozycja Y licznika rastra, 0–311.</param>
    /// <returns><see langword="true"/>, gdy zbocze zostało przyjęte.</returns>
    /// <remarks>
    /// **Pozycja jest argumentem, a nie wartością wyprowadzoną z tego schedulera.** Powód jest
    /// zapisany jako otwarte odchylenie: artykuł podaje ramę `LPX` tylko w jednym miejscu, a jego
    /// własna tabela w 3.6.3 nie zgadza się z tą ramą od cyklu 14 w górę. Przeniesienie tu stałej
    /// z licznika oznaczałoby wpisanie do modelu wartości, której źródło samo sobie przeczy, więc
    /// mapowanie pozycji wiązki na `LPX` należy do wołającego, dopóki rozbieżność nie zostanie
    /// rozstrzygnięta. Mechanizm — jedno zbocze na klatkę, zawartość rejestrów, flaga `$D019` bit 3
    /// — jest niezależny od tej rozbieżności i jest tu zaimplementowany.
    /// </remarks>
    public bool LatchLightPen(int x, int y) => _registers?.LatchLightPen(x, y) ?? false;

    /// <summary>Przechwytuje cały stan sequencera wraz ze stanem pliku rejestrów.</summary>
    /// <returns>Stan gotowy do serializacji.</returns>
    /// <remarks>
    /// Stan jest danymi: nie ma tu logiki, więc odtworzenie polega na przepisaniu wartości. Dzięki
    /// temu można wrócić do dowolnej fazy bez powtarzania obliczeń, co jest wymaganiem `VIC-F11`
    /// i zarazem powodem, dla którego kontrakt powstał przed dopisywaniem IRQ i lightpena.
    /// Plik rejestrów jest częścią stanu, bo bez niego kolejka widoczności rozjechałaby się z
    /// wartościami, które opisuje.
    /// </remarks>
    public C64VicIIState CaptureState() =>
        new(
            C64VicIIState.CurrentVersion,
            RasterLine,
            RasterCycle,
            _videoCounterBase,
            _videoCounter,
            _videoMatrixLineIndex,
            _rasterCharacterCounter,
            _denLatched,
            _displayState,
            _matrixDmaActive,
            _sampledBadLineCondition,
            _rasterIrqFiredThisLine,
            _previousRasterCompareLine,
            _cAccessFirstCycle,
            _invalidCSamples,
            _lateSchedule,
            _baHigh,
            _previousBaHigh,
            _aecHigh,
            _previousAecHigh,
            _spriteYExpansionObserved,
            (byte[])_spriteYCoordinates.Clone(),
            (byte[])_spritePointers.Clone(),
            (byte[])_spriteMemoryCounters.Clone(),
            (byte[])_spriteMemoryCounterBases.Clone(),
            (bool[])_spriteDmaActive.Clone(),
            (bool[])_spriteAdvanceLine.Clone(),
            (bool[])_spriteDisplay.Clone(),
            (bool[])_spriteCrunchPending.Clone(),
            (bool[])_spriteCrunchApplied.Clone(),
            (uint[])_spriteFetchedRows.Clone(),
            (byte[])_matrixLine.Clone(),
            (byte[])_colorLine.Clone(),
            (byte[])_graphicsLine.Clone(),
            _registers?.CaptureState());

    /// <summary>Waliduje stan bez mutowania sequencera ani pliku rejestrów.</summary>
    /// <param name="state">Stan do sprawdzenia.</param>
    /// <exception cref="ArgumentNullException">Stan ma wartość <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Nieznana wersja, zły rozmiar bufora, pozycja poza klatką albo niezgodny plik rejestrów.</exception>
    public void ValidateState(C64VicIIState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != C64VicIIState.CurrentVersion)
        {
            throw new ArgumentException(
                $"Sequencer state version {state.Version} is not supported; this model writes {C64VicIIState.CurrentVersion}.",
                nameof(state));
        }

        if (state.RasterLine < 0 || state.RasterLine >= Profile.LinesPerFrame
            || state.RasterCycle < 1 || state.RasterCycle > Profile.CyclesPerLine)
            throw new ArgumentException("The restored raster position is outside the configured VIC-II frame.", nameof(state));
        RequireLength(state.SpriteYCoordinates, 8, nameof(state.SpriteYCoordinates));
        RequireLength(state.SpritePointers, 8, nameof(state.SpritePointers));
        RequireLength(state.SpriteMemoryCounters, 8, nameof(state.SpriteMemoryCounters));
        RequireLength(state.SpriteMemoryCounterBases, 8, nameof(state.SpriteMemoryCounterBases));
        RequireLength(state.SpriteDmaActive, 8, nameof(state.SpriteDmaActive));
        RequireLength(state.SpriteAdvanceLine, 8, nameof(state.SpriteAdvanceLine));
        RequireLength(state.SpriteDisplay, 8, nameof(state.SpriteDisplay));
        RequireLength(state.SpriteCrunchPending, 8, nameof(state.SpriteCrunchPending));
        RequireLength(state.SpriteCrunchApplied, 8, nameof(state.SpriteCrunchApplied));
        RequireLength(state.SpriteFetchedRows, 8, nameof(state.SpriteFetchedRows));
        RequireLength(state.MatrixLine, C64VicIIAddressGenerator.TextLineAddresses, nameof(state.MatrixLine));
        RequireLength(state.ColorLine, C64VicIIAddressGenerator.TextLineAddresses, nameof(state.ColorLine));
        RequireLength(state.GraphicsLine, C64VicIIAddressGenerator.TextLineAddresses, nameof(state.GraphicsLine));

        // Wartości semantyczne: sprawdzane, bo stan ze spreparowanego pliku (z poprawnym CRC) inaczej przeszedłby restore
        // i wywróciłby maszynę dopiero w Tick (indeks poza buforem linii, rejestr poza oknem).
        if (state.RasterCharacterCounter > 7)
            throw new ArgumentException("The raster character counter (RC) is 0-7.", nameof(state));
        if (state.VideoCounterBase > 0x03FF || state.VideoCounter > 0x03FF)
            throw new ArgumentException("The video counters (VC, VCBASE) are 10-bit.", nameof(state));
        if (state.VideoMatrixLineIndex is < 0 or > C64VicIIAddressGenerator.TextLineAddresses
            || state.InvalidCSamples is < 0 or > C64VicIIAddressGenerator.TextLineAddresses)
            throw new ArgumentException("The video matrix line index and invalid sample count are 0-40.", nameof(state));
        if (state.PreviousRasterCompareLine < -1 || state.PreviousRasterCompareLine >= Profile.LinesPerFrame)
            throw new ArgumentException("The previous raster compare line is outside the frame.", nameof(state));
        if (state.CAccessFirstCycle < 0 || state.CAccessFirstCycle > Profile.CyclesPerLine)
            throw new ArgumentException("The first c-access cycle is outside the line.", nameof(state));
        if (state.MatrixDmaActive && state.CAccessFirstCycle < Profile.GraphicsLastCycle - 1 - (C64VicIIAddressGenerator.TextLineAddresses - 1))
            throw new ArgumentException("The first c-access cycle would overflow the 40-column matrix line.", nameof(state));
        if (state.LateSchedule is { } late)
        {
            foreach (int cycle in new[] { late.ConditionCycle, late.BaLowCycle, late.AecLowCycle, late.FirstCAccessCycle, late.LastCAccessCycle })
            {
                if (cycle < 0 || cycle > Profile.CyclesPerLine)
                    throw new ArgumentException("A late bad line schedule cycle is outside the line.", nameof(state));
            }

            if (late.CAccessCount is < 0 or > C64VicIIAddressGenerator.TextLineAddresses
                || late.InvalidSampleCount is < 0 or > C64VicIIAddressGenerator.TextLineAddresses)
                throw new ArgumentException("A late bad line schedule count is 0-40.", nameof(state));
        }

        foreach (byte counter in state.SpriteMemoryCounters)
        {
            if (counter > 0x3F)
                throw new ArgumentException("A sprite memory counter (MC) is 6-bit.", nameof(state));
        }

        foreach (byte counter in state.SpriteMemoryCounterBases)
        {
            if (counter > 0x3F)
                throw new ArgumentException("A sprite memory counter base (MCBASE) is 6-bit.", nameof(state));
        }

        // Cała walidacja, także pliku rejestrów, odbywa się przed pierwszą mutacją: błąd nie może zostawić sequencera w stanie częściowym.
        // Scheduler z plikiem rejestrów wymaga go w stanie: pominięcie zostawiłoby rejestry i kolejkę z innego momentu.
        if (_registers is not null && state.Registers is null)
            throw new ArgumentException("This scheduler owns a register file, so the state must carry one.", nameof(state));
        if (state.Registers is { } registerState)
        {
            if (_registers is null)
                throw new ArgumentException("The state carries a register file, but this scheduler has none.", nameof(state));

            C64VicIIRegisters.ValidateState(registerState);
        }
    }

    /// <summary>Odtwarza stan sequencera i plik rejestrów.</summary>
    /// <param name="state">Stan przechwycony wcześniej.</param>
    /// <exception cref="ArgumentNullException">Stan ma wartość <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Wersja stanu jest nieznana albo któryś bufor ma zły rozmiar.</exception>
    /// <remarks>
    /// Wersja jest sprawdzana, bo układ pól może się zmienić: odtworzenie stanu o nieznanej wersji
    /// dałoby cicho złe wartości zamiast błędu. Rozmiary buforów są sprawdzane z tego samego powodu —
    /// krótsza tablica oznaczałaby częściowo odtworzony sequencer.
    /// </remarks>
    public void RestoreState(C64VicIIState state)
    {
        ValidateState(state);

        RasterLine = state.RasterLine;
        RasterCycle = state.RasterCycle;
        _videoCounterBase = state.VideoCounterBase;
        _videoCounter = state.VideoCounter;
        _videoMatrixLineIndex = state.VideoMatrixLineIndex;
        _rasterCharacterCounter = state.RasterCharacterCounter;
        _denLatched = state.DenLatched;
        _displayState = state.DisplayState;
        _matrixDmaActive = state.MatrixDmaActive;
        _sampledBadLineCondition = state.SampledBadLineCondition;
        _rasterIrqFiredThisLine = state.RasterIrqFiredThisLine;
        _previousRasterCompareLine = state.PreviousRasterCompareLine;
        _cAccessFirstCycle = state.CAccessFirstCycle;
        _invalidCSamples = state.InvalidCSamples;
        _lateSchedule = state.LateSchedule;
        _baHigh = state.BaHigh;
        _previousBaHigh = state.PreviousBaHigh;
        _aecHigh = state.AecHigh;
        _previousAecHigh = state.PreviousAecHigh;
        _spriteYExpansionObserved = state.SpriteYExpansionObserved;
        state.SpriteYCoordinates.CopyTo(_spriteYCoordinates, 0);
        state.SpritePointers.CopyTo(_spritePointers, 0);
        state.SpriteMemoryCounters.CopyTo(_spriteMemoryCounters, 0);
        state.SpriteMemoryCounterBases.CopyTo(_spriteMemoryCounterBases, 0);
        state.SpriteDmaActive.CopyTo(_spriteDmaActive, 0);
        state.SpriteAdvanceLine.CopyTo(_spriteAdvanceLine, 0);
        state.SpriteDisplay.CopyTo(_spriteDisplay, 0);
        state.SpriteCrunchPending.CopyTo(_spriteCrunchPending, 0);
        state.SpriteCrunchApplied.CopyTo(_spriteCrunchApplied, 0);
        state.SpriteFetchedRows.CopyTo(_spriteFetchedRows, 0);
        state.MatrixLine.CopyTo(_matrixLine, 0);
        state.ColorLine.CopyTo(_colorLine, 0);
        state.GraphicsLine.CopyTo(_graphicsLine, 0);

        // The register file travels with the sequencer: its visibility queue counts cycles that run
        // together with the raster, so restoring one without the other would make a pending write
        // visible immediately.
        if (state.Registers is { } restoredRegisters)
            _registers!.RestoreState(restoredRegisters);
    }

    private static void RequireLength<T>(T[] values, int expected, string parameterName)
    {
        if (values is null || values.Length != expected)
            throw new ArgumentException($"Expected {expected} entries, got {values?.Length ?? 0}.", parameterName);
    }
    /// <summary>Current badline predicate for this raster line.</summary>
    public bool IsBadLine => _denLatched && Profile.IsBadLineCandidate(RasterLine, DisplayControl);

    /// <summary>Bad Line Condition sampled at the start of the current cycle, kept apart from display state.</summary>
    public bool SampledBadLineCondition => _sampledBadLineCondition;

    /// <summary>
    /// Schedule derived from the article when the condition first appeared after the cycle-14 sample,
    /// i.e. a late badline; <see langword="null"/> for a condition present at the cycle-14 sample.
    /// </summary>
    public C64VicIIBadLineSchedule? LateSchedule => _lateSchedule;

    /// <summary>First cycle of the current line in which a c-access may happen.</summary>
    public int CAccessFirstCycle => _cAccessFirstCycle;

    /// <summary>
    /// Number of c-accesses in the current line that were sampled while AEC was still high,
    /// i.e. before the VIC took the bus. These slots hold the invalid sample, not memory data.
    /// </summary>
    public int InvalidCSamples => _invalidCSamples;

    /// <summary>Mask of sprites whose display is currently turned on.</summary>
    /// <remarks>
    /// The article turns display on in cycle 58 when the sprite's DMA is on and its Y coordinate
    /// matches, and turns it off only when the DMA is off. The bit therefore stays set while the
    /// sprite's 21 lines are scanned out, and is separate from DMA being active.
    /// </remarks>
    public byte SpriteDisplayMask
    {
        get
        {
            byte mask = 0;
            for (int sprite = 0; sprite < 8; sprite++)
            {
                if (_spriteDisplay[sprite])
                    mask |= (byte)(1 << sprite);
            }

            return mask;
        }
    }

    /// <summary>Mask of sprites with active DMA, i.e. performing p- and s-accesses.</summary>
    public byte SpriteDmaMask
    {
        get
        {
            byte mask = 0;
            for (int sprite = 0; sprite < 8; sprite++)
            {
                if (_spriteDmaActive[sprite])
                    mask |= (byte)(1 << sprite);
            }

            return mask;
        }
    }

    /// <summary>Mask of sprites whose advance line flip-flop is currently set.</summary>
    public byte SpriteAdvanceLineMask
    {
        get
        {
            byte mask = 0;
            for (int sprite = 0; sprite < 8; sprite++)
            {
                if (_spriteAdvanceLine[sprite])
                    mask |= (byte)(1 << sprite);
            }

            return mask;
        }
    }

    /// <summary>Mask of sprites whose MCBASE was set by the crunch formula in the current line.</summary>
    /// <remarks>
    /// The pending flag is consumed in cycle 16 itself, so this records what the formula actually
    /// did. It is cleared at the start of each line, which makes it observable after the fact.
    /// </remarks>
    public byte SpriteCrunchMask
    {
        get
        {
            byte mask = 0;
            for (int sprite = 0; sprite < 8; sprite++)
            {
                if (_spriteCrunchApplied[sprite])
                    mask |= (byte)(1 << sprite);
            }

            return mask;
        }
    }

    private byte SpriteEnableMask => _registers?.SpriteEnable ?? _spriteEnableMask;

    private byte SpriteYExpansionMask => _registers?.SpriteYExpansion ?? _spriteYExpansionMask;

    private byte SpriteYCoordinate(int sprite) => _registers?.SpriteY(sprite) ?? _spriteYCoordinates[sprite];

    /// <summary>Bieżące MC wskazanego sprite’a, czyli licznik danych MOB.</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <exception cref="ArgumentOutOfRangeException">Indeks jest spoza zakresu 0–7.</exception>
    public byte SpriteMemoryCounter(int sprite) => sprite is >= 0 and <= 7
        ? _spriteMemoryCounters[sprite]
        : throw new ArgumentOutOfRangeException(nameof(sprite), sprite, "Sprite index must be between 0 and 7.");

    /// <summary>Bieżące MCBASE wskazanego sprite’a, z którego ładowane jest MC.</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <exception cref="ArgumentOutOfRangeException">Indeks jest spoza zakresu 0–7.</exception>
    public byte SpriteMemoryCounterBase(int sprite) => sprite is >= 0 and <= 7
        ? _spriteMemoryCounterBases[sprite]
        : throw new ArgumentOutOfRangeException(nameof(sprite), sprite, "Sprite index must be between 0 and 7.");

    /// <summary>Ostatnio pobrany 24-bitowy wiersz wskazanego sprite’a.</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <exception cref="ArgumentOutOfRangeException">Indeks jest spoza zakresu 0–7.</exception>
    /// <remarks>
    /// Wiersz składa się z bajtów faktycznie odczytanych w s-accessach, w kolejności z reguły 5
    /// artykułu, więc nadaje się bezpośrednio do
    /// <see cref="C64VicIISpriteRenderer.PixelAt"/>.
    /// </remarks>
    public uint SpriteFetchedRow(int sprite) => sprite is >= 0 and <= 7
        ? _spriteFetchedRows[sprite]
        : throw new ArgumentOutOfRangeException(nameof(sprite), sprite, "Sprite index must be between 0 and 7.");

    /// <summary>Buduje osiem wpisów linii dla sprite’ów, gotowych do nałożenia na grafikę.</summary>
    /// <returns>Wpisy w kolejności numerów sprite’ów.</returns>
    /// <exception cref="NotSupportedException">Scheduler nie jest podłączony do rejestru rejestrów.</exception>
    /// <remarks>
    /// Współrzędne X, kolory i bity MxDP/MxMC/MxXE pochodzą z rejestru, a wiersz danych i stan
    /// wyświetlania z tego schedulera, więc wpisy opisują sprite’y tak, jak wyglądają w chwili
    /// wywołania. Bez podłączonego rejestru nie ma skąd wziąć tych rejestrów, więc metoda odmawia,
    /// zamiast zgadywać wartości.
    /// Wiersz jest ostatnio pobranym wierszem danego sprite’a: artykuł mówi, że s-accessy dla
    /// sprite’ów 0–2 wypadają w linii poprzedniej, a dla 3–7 w bieżącej, więc opóźnienie o jedną
    /// linię dla 0–2 wymaga osobnego potoku i nie jest tu twierdzone.
    /// </remarks>
    public C64VicIISpriteLineEntry[] BuildSpriteLineLayer()
    {
        var entries = new C64VicIISpriteLineEntry[C64VicIIPriorityMux.SpriteCount];
        BuildSpriteLineLayer(entries);
        return entries;
    }

    /// <summary>Wypełnia istniejący bufor ośmioma wpisami linii, żeby kompozytor nie alokował ich co linię.</summary>
    /// <param name="entries">Bufor o dokładnie ośmiu elementach; wpisy są zastępowane w kolejności numerów sprite’ów.</param>
    /// <exception cref="NotSupportedException">Scheduler nie jest podłączony do rejestru rejestrów.</exception>
    /// <exception cref="ArgumentException">Bufor nie ma ośmiu elementów.</exception>
    public void BuildSpriteLineLayer(C64VicIISpriteLineEntry[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (_registers is null)
            throw new NotSupportedException(
                "Sprite line entries need the register file for $D000-$D01D and $D025-$D02E.");
        if (entries.Length != C64VicIIPriorityMux.SpriteCount)
            throw new ArgumentException($"The sprite layer needs exactly {C64VicIIPriorityMux.SpriteCount} entries.", nameof(entries));

        for (var sprite = 0; sprite < entries.Length; sprite++)
        {
            int bit = 1 << sprite;
            entries[sprite] = new C64VicIISpriteLineEntry(
                new C64VicIISpriteAttributes(
                    XCoordinate: _registers.SpriteXCoordinate(sprite),
                    Color: _registers.SpriteColor(sprite),
                    MulticolorColor0: _registers.SpriteMulticolorColor0,
                    MulticolorColor1: _registers.SpriteMulticolorColor1,
                    Multicolor: (_registers.SpriteMulticolor & bit) != 0,
                    XExpanded: (_registers.SpriteXExpansion & bit) != 0,
                    BehindForeground: (_registers.SpritePriority & bit) != 0),
                _spriteFetchedRows[sprite],
                Visible: _spriteDisplay[sprite]);
        }
    }

    /// <summary>Number of completed c-accesses in the current line, i.e. the video matrix line index.</summary>
    public int VideoMatrixLineIndex => _videoMatrixLineIndex;

    /// <summary>Number of line-buffer columns that hold data fetched in this line.</summary>
    public int ValidMatrixColumns => _videoMatrixLineIndex;

    /// <summary>Current BA level; low means VIC warned the CPU about an upcoming takeover.</summary>
    public bool BaHigh => _baHigh;

    /// <summary>BA level in the previous cycle.</summary>
    public bool PreviousBaHigh => _previousBaHigh;

    /// <summary>Current phi2 ownership: high is CPU, low is the VIC master.</summary>
    public bool AecHigh => _aecHigh;

    /// <summary>phi2 ownership in the previous cycle.</summary>
    public bool PreviousAecHigh => _previousAecHigh;

    /// <summary>Immutable snapshot of the Bad Line, display, counter and arbitration state for this cycle.</summary>
    public C64VicIIBadLineState BadLineState => new(
        RasterLine,
        RasterCycle,
        _sampledBadLineCondition,
        _denLatched,
        _displayState,
        _matrixDmaActive,
        _cAccessFirstCycle,
        _videoCounter,
        _videoCounterBase,
        _rasterCharacterCounter,
        _videoMatrixLineIndex,
        ValidMatrixColumns,
        _baHigh,
        _previousBaHigh,
        _aecHigh,
        _previousAecHigh);

    /// <summary>Current 10-bit VC base.</summary>
    public ushort VideoCounterBase => _videoCounterBase;

    /// <summary>Current 10-bit video matrix counter.</summary>
    public ushort VideoCounter => _videoCounter;

    /// <summary>Current 3-bit raster character row.</summary>
    public byte RasterCharacterCounter => _rasterCharacterCounter;

    /// <summary>Whether the text/bitmap sequencing logic is currently in display state.</summary>
    public bool DisplayState => _displayState;

    /// <summary>Current 40 fetched screen codes.</summary>
    public ReadOnlyMemory<byte> MatrixLine => _matrixLine;

    /// <summary>Current 40 fetched color nibbles.</summary>
    public ReadOnlyMemory<byte> ColorLine => _colorLine;

    /// <summary>Applies a scripted D011 value before the next cycle-start sample, through cycle 14.</summary>
    public void WriteDisplayControl(byte value)
    {
        if (RasterCycle > Profile.BadLineSampleCycle)
            throw new NotSupportedException("D011 changes after the cycle-14 sample require unsupported late-transition behavior.");
        if (_registers is not null)
            _registers.Write(0x11, value);
        else
            _d011 = value;
        if (RasterLine == Profile.DenLatchLine && (value & Profile.DenMask) != 0)
            _denLatched = true;
    }

    private Func<byte?, C64VicFetch?>? _spritePointerFetch;
    private int _pendingPointerSprite;
    private ushort? _resolvedPhi2Address;

    /// <summary>Adres danych sprite'a wyliczany z wartości wskaźnika odczytanej w phi1 tego samego cyklu.</summary>
    private C64VicFetch? ResolveSpritePointerFetch(byte? pointer)
    {
        if (!pointer.HasValue)
            return null;

        var address = (ushort)((pointer.Value << 6) | _spriteMemoryCounters[_pendingPointerSprite]);
        _resolvedPhi2Address = address;
        return new C64VicFetch(_bank, address);
    }

    /// <summary>Executes one phi1/phi2 cycle, including badline BA warning and matrix/Color RAM fetches.</summary>
    public C64VicIIPhaseResult Tick()
    {
        int cycle = RasterCycle;
        int line = RasterLine;
        if (_registers is not null)
        {
            _registers.RasterLine = line;
            _registers.Position = C64CyclePosition.Start;
        }
        if (cycle == 1)
        {
            if (RasterLine == 0)
            {
                _denLatched = false;
                _displayState = false;
                _videoCounterBase = 0;
                _rasterCharacterCounter = 0;
                // Article 3.11: the lightpen trigger is released at the start of the next frame,
                // so a new frame may accept one edge again. The latched position stays readable.
                _registers?.ReleaseLightPenTrigger();
            }
            if (RasterLine == Profile.DenLatchLine && (DisplayControl & Profile.DenMask) != 0)
                _denLatched = true;
        }

        // Article 3.12: the raster compare runs in cycle 1 of every line, and in cycle 2 of line 0.
        // The latch is per line, so a second match in the same line cannot fire again - which is what
        // makes "the interrupt can never occur more than once per raster line" true even when a write
        // moves the compare value onto the current line.
        if (cycle == 1)
            _rasterIrqFiredThisLine = false;
        int rasterCompareCycle = RasterLine == 0 ? 2 : 1;
        if (cycle == rasterCompareCycle && RasterLine == RasterCompareLine)
            RaiseRasterIrqOnce();

        int spriteZeroPointerCycle = Profile.SpritePointerCycle(0);
        int matrixFirstCycle = Profile.GraphicsFirstCycle - 1;
        int matrixLastCycle = Profile.GraphicsLastCycle - 1;
        int baFirstCycle = Profile.BadLineSampleCycle - 2;
        if (cycle == 1)
            _lateSchedule = null;
        if (cycle == 1)
            _invalidCSamples = 0;
        if (cycle == 1)
            Array.Clear(_spriteCrunchApplied);
        if (cycle == 1)
            Array.Clear(_graphicsLine);
        _sampledBadLineCondition = IsBadLine;

        if (cycle == spriteZeroPointerCycle - 3 || cycle == spriteZeroPointerCycle - 2)
            StartSpriteDmaForRasterCompare();
        if (cycle == Profile.GraphicsFirstCycle)
        {
            DetectSpriteCrunch();
            AdvanceSpriteRows();
        }
        if (cycle == spriteZeroPointerCycle)
            LoadSpriteMemoryCounters();
        bool isBadLine = _sampledBadLineCondition;

        // A condition that first appears after the cycle-14 sample is a late badline. The VIC only
        // takes the bus from that point on, so fewer c-accesses fit before cycle 54 and the first
        // few happen while AEC is still high. The schedule for that case is derived from the
        // article rules, not from the positional sample used for a condition already present.
        bool lateOnset = isBadLine
            && cycle > Profile.BadLineSampleCycle
            && cycle <= matrixLastCycle
            && !_matrixDmaActive;
        if (lateOnset)
        {
            _lateSchedule = C64VicIIBadLineTiming.Derive(Profile, cycle);
            _cAccessFirstCycle = _lateSchedule.Value.FirstCAccessCycle;
            _matrixDmaActive = true;
            _videoCounter = _videoCounterBase;
            _videoMatrixLineIndex = 0;
        }

        if (isBadLine)
            _displayState = true;
        if (cycle == Profile.BadLineSampleCycle)
        {
            _videoCounter = _videoCounterBase;
            _videoMatrixLineIndex = 0;
            _matrixDmaActive = isBadLine;
            _cAccessFirstCycle = matrixFirstCycle;
            if (isBadLine)
            {
                _rasterCharacterCounter = 0;
            }
        }

        var (phi1Kind, spriteIndex, column, phi1Address, phi1SpriteDataByte) = PlanPhi1(cycle);

        // BA/AEC must be known before the phi2 slot is planned: the VIC may only sample
        // when it actually owns phi2, and a sprite warning can take phi2 even on a badline.
        bool spriteBaLow = false;
        bool spriteAecLow = false;
        for (int currentSprite = 0; currentSprite < 8; currentSprite++)
        {
            if (!_spriteDmaActive[currentSprite])
                continue;
            int pointerCycle = Profile.SpritePointerCycle(currentSprite);
            int cycleOffset = (cycle - pointerCycle + Profile.CyclesPerLine) % Profile.CyclesPerLine;
            spriteBaLow |= cycleOffset >= Profile.CyclesPerLine - 3 || cycleOffset <= 1;
            spriteAecLow |= cycleOffset <= 1;
        }

        // The schedule applies for the rest of the line, so the BA and AEC windows must come from
        // _lateSchedule, not from the cycle-local detection flag.
        bool late = _lateSchedule is not null;
        bool baHigh = !(isBadLine && cycle >= (late ? _lateSchedule!.Value.BaLowCycle : baFirstCycle) && cycle <= matrixLastCycle) && !spriteBaLow;
        bool aecHigh = !(isBadLine && cycle >= (late ? _lateSchedule!.Value.AecLowCycle : matrixFirstCycle) && cycle <= matrixLastCycle) && !spriteAecLow;
        _previousBaHigh = _baHigh;
        _previousAecHigh = _aecHigh;
        _baHigh = baHigh;
        _aecHigh = aecHigh;

        bool isCAccessCycle = _matrixDmaActive && cycle >= _cAccessFirstCycle && cycle <= matrixLastCycle;
        bool cAccessOwnedByVic = isCAccessCycle && !aecHigh;

        C64VicIIAccessKind phi2Kind = C64VicIIAccessKind.Cpu;
        ushort? phi2Address = null;        ushort? colorRamOffset = null;
        C64VicFetch? phi2Fetch = null;
        Func<byte?, C64VicFetch?>? phi2FetchFactory = null;
        int? phi2SpriteDataByte = null;
        int cAccessColumn = -1;
        bool invalidCSample = false;
        if (isCAccessCycle)
        {
            cAccessColumn = cycle - _cAccessFirstCycle;

            // VMLI still advances and the read still lands in the video matrix line; only the
            // value read is not memory data. The article describes the bus during that window:
            // D0-D7 are tri-stated (so data reads $FF) and the low nibble of the byte the CPU
            // presents becomes the colour, because switch U16 connects CPU D0-D3 to color RAM
            // D8-D13 while AEC is high.
            ushort sampleOffset = (ushort)((_videoCounterBase + cAccessColumn) & 0x03FF);
            phi2Kind = C64VicIIAccessKind.Matrix;
            phi2Address = (ushort)(MatrixBase | sampleOffset);
            colorRamOffset = sampleOffset;
            if (!cAccessOwnedByVic)
            {
                invalidCSample = true;
                _invalidCSamples++;
            }
            else
            {
                phi2Fetch = new C64VicFetch(_bank, phi2Address.Value, colorRamOffset);
            }
        }
        else if (phi1Kind == C64VicIIAccessKind.SpritePointer
            && spriteIndex is { } pointerSprite
            && _spriteDmaActive[pointerSprite])
        {
            phi2Kind = C64VicIIAccessKind.SpriteData;
            phi2SpriteDataByte = 0;
            // Delegat bez domknięcia: lambda przechwytująca zmienne lokalne alokowałaby obiekt na każdy takt.
            _pendingPointerSprite = pointerSprite;
            _resolvedPhi2Address = null;
            phi2FetchFactory = _spritePointerFetch ??= ResolveSpritePointerFetch;
        }
        else if (phi1SpriteDataByte == 1 && spriteIndex is { } dataSprite && _spriteDmaActive[dataSprite])
        {
            phi2Kind = C64VicIIAccessKind.SpriteData;
            phi2SpriteDataByte = 2;
            phi2Address = SpriteDataAddress(dataSprite, (byte)((_spriteMemoryCounters[dataSprite] + 1) & 0x3F));
            phi2Fetch = new C64VicFetch(_bank, phi2Address.Value);
        }

        bool planBaHigh = baHigh;
        bool planAecHigh = aecHigh;
        (_baHigh, _aecHigh) = (planBaHigh, planAecHigh);
        var plan = new C64VicIIPhasePlan(
            RasterLine,
            cycle,
            phi1Kind,
            phi2Kind,
            spriteIndex,
            column,
            phi1Address,
            phi2Address,
            colorRamOffset,
            isBadLine,
            planBaHigh,
            planAecHigh,
            phi1SpriteDataByte,
            phi2SpriteDataByte);

        // Phi1 belongs to the VIC, so the CPU write can only happen in phi2. The position is
        // advanced before the host tick, which is when the decoder forwards the write.
        if (_registers is not null)
            _registers.Position = C64CyclePosition.Phi2;

        C64CycleResult bus = _host.Tick(new C64CycleSlot(
            RdyHigh: planBaHigh,
            AecHigh: planAecHigh,
            VicPhi1Fetch: new C64VicFetch(_bank, phi1Address),
            VicPhi2Fetch: phi2Fetch), phi2FetchFactory);

        if (phi1Kind == C64VicIIAccessKind.SpritePointer && spriteIndex is { } fetchedPointerSprite && bus.VicPhi1Value.HasValue)
            _spritePointers[fetchedPointerSprite] = bus.VicPhi1Value.Value;

        // Keep the g-access byte: it is the pixel pattern of the line, and only the scheduler knows the
        // slot plan that produced it. Unlike the character code it is not recoverable from the matrix line,
        // because in the bitmap modes the address comes from VC.
        if (phi1Kind == C64VicIIAccessKind.Graphics && column is { } graphicsColumn && bus.VicPhi1Value.HasValue)
            _graphicsLine[graphicsColumn] = bus.VicPhi1Value.Value;

        if (isCAccessCycle && cAccessColumn >= 0)
        {
            if (invalidCSample)
            {
                // The VIC stores what it saw on the bus, not memory data: $FF for D0-D7 and the
                // low nibble of the byte the CPU presents for the colour nibble.
                byte presented = _host.ReadBaseRam(_host.CpuProgramCounter);
                _matrixLine[cAccessColumn] = C64VicIIBadLineTiming.InvalidSampleData;
                _colorLine[cAccessColumn] = (byte)(presented & 0x0F);
            }
            else
            {
                _matrixLine[cAccessColumn] = bus.VicPhi2Value
                    ?? throw new InvalidOperationException("VIC matrix phase returned no screen byte.");
                _colorLine[cAccessColumn] = bus.VicPhi2ColorValue
                    ?? throw new InvalidOperationException("VIC matrix phase returned no Color RAM nibble.");
            }

            _videoMatrixLineIndex = cAccessColumn + 1;
        }

        if (phi1SpriteDataByte == 1 && spriteIndex is { } phi1DataSprite)
        {
            if (bus.VicPhi1Value.HasValue)
                SetSpriteFetchedByte(phi1DataSprite, byteIndex: 1, bus.VicPhi1Value.Value);
            IncrementSpriteMemoryCounter(phi1DataSprite);
        }

        if (phi2SpriteDataByte.HasValue && spriteIndex is { } phi2DataSprite)
        {
            if (bus.VicPhi2Value.HasValue)
                SetSpriteFetchedByte(phi2DataSprite, phi2SpriteDataByte.Value, bus.VicPhi2Value.Value);
            IncrementSpriteMemoryCounter(phi2DataSprite);
        }

        if (phi1Kind == C64VicIIAccessKind.Graphics && column.HasValue && _displayState)
        {
            _videoCounter = (ushort)((_videoCounter + 1) & 0x03FF);
        }

        if (cycle == Profile.Cycle58Sample && _displayState)
        {
            if (_rasterCharacterCounter == 7)
            {
                // Rule 5: RC = 7 finishes the text line and loads VCBASE from VC. The load also
                // happens while a Bad Line Condition keeps the sequencer in display state, and that
                // is what makes the DMA-delay misalignment survive into the following lines: the
                // next line reloads VC from a VCBASE that is no longer a multiple of 40.
                _videoCounterBase = _videoCounter;
                if (isBadLine)
                {
                    _rasterCharacterCounter = 0;
                }
                else
                {
                    _displayState = false;
                }
            }
            else
            {
                _rasterCharacterCounter = (byte)((_rasterCharacterCounter + 1) & 7);
            }
        }

        if (cycle == spriteZeroPointerCycle - 2)
            UpdateSpriteAdvanceFlipFlops();

        AdvanceRasterCycle();
        // Adres sprite'a zależny od wskaźnika z phi1 jest znany dopiero po takcie hosta.
        if (phi2FetchFactory is not null && _resolvedPhi2Address is { } resolvedPhi2Address)
            phi2Address = resolvedPhi2Address;
        if (phi2Address != plan.Phi2Address)
            plan = plan with { Phi2Address = phi2Address };
        C64CpuAccess? cpuAccess = bus.CpuTransfer is { } transfer
            ? new C64CpuAccess(line, cycle, C64BusPhase.Phi2, transfer)
            : null;

        // Reaching the end of the cycle is what makes a phi2 write visible. The sequencer
        // read its inputs at the start of this cycle, so the write cannot affect them.
        if (_registers is not null)
        {
            _registers.Position = C64CyclePosition.End;
            _registers.AdvanceCycle();
            _registers.ApplyThrough(C64CyclePosition.End);
        }

        // The IRQ output is a level derived from the latch and the mask, so it is recomputed here,
        // once per cycle, after everything this cycle made visible. A program that clears the latch
        // by writing a 1 to $D019 or disables the source in $D01A drops the line at the next cycle boundary,
        // which is the same baseline the register queue uses.
        //
        // Article 3.12 also allows a write to $d011/$d012 to trigger the raster interrupt immediately,
        // because the compare value is applied at once. Watching the compare value rather than the
        // write path keeps that true for every source of the change, and the per-line latch keeps it
        // to one interrupt per line.
        int compare = RasterCompareLine;
        if (compare != _previousRasterCompareLine)
        {
            _previousRasterCompareLine = compare;
            if (RasterLine == compare)
                RaiseRasterIrqOnce();
        }

        UpdateIrqLine();

        // A CPU write to the VIC window is reported at the cycle it actually happened.
        // The line-start and cycle-14 samples have already run, so the write never
        // retroactively changes this cycle's sampled condition.
        C64VicIIRegisterWrite? registerWrite =
            bus.CpuTransfer is { IsWrite: true, Completed: true } write
            && TryDecodeVicRegister(write.Address, out ushort registerOffset)
                ? new C64VicIIRegisterWrite(line, cycle, registerOffset, write.Value!.Value)
                : null;

        return new C64VicIIPhaseResult(plan, bus, cpuAccess, registerWrite);
    }

    private static bool TryDecodeVicRegister(ushort address, out ushort offset)
    {
        offset = C64IoWindows.Vic.OffsetOf(address);
        return C64IoWindows.Vic.Contains(address);
    }

    /// <summary>Podaje poziom linii IRQ VIC na wejście IRQ procesora.</summary>
    /// <remarks>
    /// Poziom jest **wyliczany** z zatrzasku `$D019` i maski `$D01A`, a nie przechowywany, więc nie
    /// może się rozjechać z rejestrem. Bez pliku rejestrów nie ma zatrzasku do odczytania, a linia
    /// nie należy do tego schedulera — wtedy nic nie jest podawane, żeby nie zgasić przerwania
    /// pochodzącego z innego urządzenia.
    /// </remarks>
    private void UpdateIrqLine()
    {
        if (_registers is null)
            return;

        _host.SetIrqSource(C64InterruptSource.Vic, _registers.IrqAsserted);
    }

    /// <summary>Podnosi flagę przerwania rastrowego najwyżej raz na linię.</summary>
    /// <remarks>
    /// Artykuł 3.12 zastrzega, że przerwanie rastrowe „can never occur more than once per raster
    /// line”, mimo że zapis do `$d011`/`$d012` może je wywołać natychmiast. Zatrzask per linia jest
    /// więc częścią reguły, a nie optymalizacją: bez niego przeniesienie wartości porównania na
    /// bieżącą linię podnosiłoby flagę w każdym kolejnym cyklu.
    /// </remarks>
    private void RaiseRasterIrqOnce()
    {
        if (_registers is null || _rasterIrqFiredThisLine)
            return;

        _registers.RaiseIrq(C64VicIIIrqFlags.Raster);
        _rasterIrqFiredThisLine = true;
    }

    private (C64VicIIAccessKind Kind, int? Sprite, int? Column, ushort Address, int? SpriteDataByte) PlanPhi1(int cycle)
    {
        for (int spriteIndex = 0; spriteIndex < 8; spriteIndex++)
        {
            if (_spriteDmaActive[spriteIndex] && cycle == Profile.SpritePointerCycle(spriteIndex) + 1)
            {
                ushort dataAddress = SpriteDataAddress(spriteIndex, _spriteMemoryCounters[spriteIndex]);
                return (C64VicIIAccessKind.SpriteData, spriteIndex, null, dataAddress, 1);
            }
        }

        (C64VicIIAccessKind slotKind, int? slotSprite, int? slotColumn, ushort slotAddress) =
            C64VicIIPhi1Planner.PlanPhi1(Profile, RasterLine, cycle, MatrixBase, DisplayControl);
        if (slotKind != C64VicIIAccessKind.Idle || slotColumn is null)
            return (slotKind, slotSprite, slotColumn, slotAddress, null);

        if (_displayState)
            return (C64VicIIAccessKind.Graphics, null, slotColumn,
                C64VicIIAddressGenerator.GraphicsAddress(
                    Mode,
                    CharacterBase,
                    _videoCounter,
                    _rasterCharacterCounter,
                    _matrixLine[slotColumn.Value]), null);

        return (C64VicIIAccessKind.Idle, null, slotColumn, C64VicIIPhi1Planner.IdleAddressFor(DisplayControl), null);
    }

    private void StartSpriteDmaForRasterCompare()
    {
        byte rasterY = (byte)RasterLine;
        byte enable = SpriteEnableMask;
        for (int sprite = 0; sprite < 8; sprite++)
        {
            if ((enable & (1 << sprite)) == 0
                || _spriteDmaActive[sprite]
                || SpriteYCoordinate(sprite) != rasterY)
                continue;

            _spriteDmaActive[sprite] = true;
            _spriteMemoryCounterBases[sprite] = 0;
            _spriteAdvanceLine[sprite] = true;
        }
    }

    private void UpdateSpriteAdvanceFlipFlops()
    {
        byte expansion = SpriteYExpansionMask;
        for (int sprite = 0; sprite < 8; sprite++)
        {
            if (!_spriteDmaActive[sprite])
                continue;
            if ((expansion & (1 << sprite)) != 0)
                _spriteAdvanceLine[sprite] = !_spriteAdvanceLine[sprite];
            else
                _spriteAdvanceLine[sprite] = true;
        }

        _spriteYExpansionObserved = expansion;
    }

    /// <summary>
    /// Detects MxYE bits cleared after the flip-flop update and arms the crunch formula for cycle 16.
    /// </summary>
    /// <remarks>
    /// The article names cycle 15 and assumes the register change is visible within that cycle.
    /// This engine only has a confirmed baseline for write visibility, namely that a phi2 write
    /// is visible from the next cycle, so the cleared bit is observed in cycle 16 here. The
    /// formula itself is taken verbatim from the article; only the observing cycle differs, and
    /// that difference follows from the unconfirmed D017 visibility rather than from a guess.
    /// </remarks>
    private void DetectSpriteCrunch()
    {
        byte expansion = SpriteYExpansionMask;
        byte cleared = (byte)(_spriteYExpansionObserved & ~expansion);
        _spriteYExpansionObserved = expansion;
        if (cleared == 0)
            return;

        for (int sprite = 0; sprite < 8; sprite++)
        {
            if ((cleared & (1 << sprite)) == 0)
                continue;
            if (_spriteAdvanceLine[sprite])
                continue;

            _spriteAdvanceLine[sprite] = true;
            _spriteCrunchPending[sprite] = true;
        }
    }

    private void AdvanceSpriteRows()
    {
        for (int sprite = 0; sprite < 8; sprite++)
        {
            if (!_spriteDmaActive[sprite] || !_spriteAdvanceLine[sprite])
                continue;

            if (_spriteCrunchPending[sprite])
            {
                // Article rule 7a: MCBASE is set to a mix of MCBASE and MC instead of MC alone.
                _spriteMemoryCounterBases[sprite] = C64VicIISpriteTiming.CrunchMemoryCounterBase(
                    _spriteMemoryCounterBases[sprite],
                    _spriteMemoryCounters[sprite]);
                _spriteCrunchPending[sprite] = false;
                _spriteCrunchApplied[sprite] = true;
            }
            else
            {
                _spriteMemoryCounterBases[sprite] = _spriteMemoryCounters[sprite];
            }

            if (C64VicIISpriteTiming.IsFinalRow(_spriteMemoryCounterBases[sprite]))
                _spriteDmaActive[sprite] = false;
        }
    }

    /// <summary>
    /// Rule 4: in cycle 58 the MC of a sprite with running DMA is loaded from MCBASE and the
    /// display is turned on when the Y coordinate matches the raster line.
    /// </summary>
    /// <remarks>
    /// The article turns the display off only when the DMA is off, so a sprite whose DMA runs but
    /// whose Y coordinate no longer matches keeps its display. That latch is what makes one
    /// s-access triple per line cover the whole sprite height: recomputing the display as
    /// <c>Y == raster</c> on every line would show a sprite for a single raster line only.
    /// </remarks>
    private void LoadSpriteMemoryCounters()
    {
        byte rasterY = (byte)RasterLine;
        for (int sprite = 0; sprite < 8; sprite++)
        {
            if (!_spriteDmaActive[sprite])
            {
                _spriteDisplay[sprite] = false;
                continue;
            }

            _spriteMemoryCounters[sprite] = _spriteMemoryCounterBases[sprite];
            if (SpriteYCoordinate(sprite) == rasterY)
                _spriteDisplay[sprite] = true;
        }
    }

    private void IncrementSpriteMemoryCounter(int sprite) =>
        _spriteMemoryCounters[sprite] = (byte)((_spriteMemoryCounters[sprite] + 1) & 0x3F);

    /// <summary>Wpisuje pobrany bajt s-accessu na właściwą pozycję wiersza sprite’a.</summary>
    /// <param name="sprite">Indeks sprite’a 0–7.</param>
    /// <param name="byteIndex">0 dla bajtu z p-accessu, 1 i 2 dla dwóch kolejnych s-accessów.</param>
    /// <param name="value">Bajt odczytany z pamięci.</param>
    /// <remarks>
    /// Artykuł, reguła 5: dane pierwszego s-accessu trafiają do górnych ośmiu bitów rejestru
    /// przesuwającego, drugiego do środkowych, trzeciego do dolnych.0 odpowiada temu
    /// <see cref="C64VicIISpriteRenderer.PackRow"/>.
    /// </remarks>
    private void SetSpriteFetchedByte(int sprite, int byteIndex, byte value)
    {
        int shift = (2 - byteIndex) * 8;
        _spriteFetchedRows[sprite] = (_spriteFetchedRows[sprite] & ~(0xFFu << shift)) | ((uint)value << shift);
    }

    private ushort SpriteDataAddress(int sprite, byte memoryCounter) =>
        (ushort)((_spritePointers[sprite] << 6) | memoryCounter);

    private void AdvanceRasterCycle()
    {
        C64VicIISlot next = Profile.Advance(Slot);
        RasterLine = next.RasterLine;
        RasterCycle = next.RasterCycle;
    }
}
