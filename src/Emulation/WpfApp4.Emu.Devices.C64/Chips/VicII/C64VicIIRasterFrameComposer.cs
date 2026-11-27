namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Composes one VIC-II frame from raster lines already executed by a scheduler.</summary>
/// <remarks>
/// This component never advances the machine. Offline rendering and the live machine runtime use
/// the same line-composition path, so observing a frame cannot add CPU or chip cycles.
/// </remarks>
public sealed class C64VicIIRasterFrameComposer
{
    private readonly C64VicIIPalRasterScheduler _scheduler;
    private readonly C64VicIIRegisters _registers;
    private readonly C64VicIIBorderGeometry _geometry;
    private readonly C64VicIITimingProfile _profile;
    private readonly C64VicIIBorderUnit _border;
    private readonly C64VicIIVideoPixel[] _linePixels;
    private readonly byte[] _graphics = new byte[C64VicIIPixelGenerator.CharactersPerLine];
    private readonly byte[] _colors = new byte[C64VicIIPixelGenerator.CharactersPerLine];
    private readonly byte[] _matrix = new byte[C64VicIIPixelGenerator.CharactersPerLine];

    private readonly C64VicIIVideoPixel[]?[] _pixelRing;
    private int _ringIndex;
    private C64VicIIVideoPixel[] _pixels = [];
    private readonly C64VicIIVideoPixel[]?[] _visibleRing;
    private int _visibleRingIndex;
    private C64VicIIVideoPixel[] _visiblePixels = [];
    private int _visibleHeight;
    private readonly C64VicIISpriteLineEntry[] _spriteLayer = new C64VicIISpriteLineEntry[C64VicIIPriorityMux.SpriteCount];
    private bool _spritesVisible;
    private int _lineStateLine = -1;
    private bool _denSet;
    private int _xscroll;
    private int _windowLeft;
    private int _windowTop;
    private int _height;
    private C64VicIIMode _mode;
    private byte _borderColor;
    private C64VicIIBackground _background;
    private C64VicIIMode _frameMode;
    private byte _frameBorderColor;
    private C64VicIIBackground _frameBackground;
    private byte _spriteSprite;
    private byte _spriteData;

    /// <summary>Creates a compositor for the supplied already-wired VIC scheduler.</summary>
    /// <param name="pixelBufferRing">
    /// Zero (default) allocates a new pixel array for every frame, so frames stay valid forever. A positive value
    /// reuses that many buffers in turn: a frame stays intact only until <paramref name="pixelBufferRing"/> − 1 later
    /// frames have started, which removes the large-object allocation (hundreds of kilobytes per frame) that would
    /// otherwise trigger a full blocking garbage collection every few frames in a live machine.
    /// </param>
    public C64VicIIRasterFrameComposer(
        C64VicIIPalRasterScheduler scheduler,
        C64VicIIRegisters registers,
        C64VicIIBorderGeometry geometry,
        int pixelBufferRing = 0)
    {
        if (pixelBufferRing < 0 || pixelBufferRing == 1)
            throw new ArgumentOutOfRangeException(nameof(pixelBufferRing), "The ring needs at least two buffers, or zero for no reuse.");
        _pixelRing = new C64VicIIVideoPixel[pixelBufferRing][];
        _visibleRing = new C64VicIIVideoPixel[pixelBufferRing][];
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(registers);
        _scheduler = scheduler;
        _registers = registers;
        _geometry = geometry;
        _profile = scheduler.Profile;
        _linePixels = new C64VicIIVideoPixel[C64VicIIScanlineComposer.DotsPerRasterLine(_profile, geometry)];
        _border = C64VicIIBorderUnit.ForProfile(_profile, geometry);
        _border.Reset();
    }

    /// <summary>
    /// Cycle after which the per-line state (colours, mode, XSCROLL, sprites) is sampled. It is the first
    /// c-access cycle, so a register write made during the previous line's tail or the current line's
    /// start already counts, while a later raster-split write waits for the next line.
    /// </summary>
    public const int LineStateCaptureCycle = 16;

    /// <summary>Captures frame-level VIC settings and prepares a fresh output buffer.</summary>
    /// <remarks>
    /// Only the geometry (CSEL, the window height from RSEL) is frozen for the frame. Background and border
    /// colours, the graphics mode, XSCROLL and the sprite layer are sampled for every line by
    /// <see cref="CaptureLineState"/>, because programs that split the screen with raster interrupts
    /// rewrite them in the middle of the frame. The frame-level copies kept here only describe the frame.
    /// </remarks>
    public void BeginFrame()
    {
        _border.ColumnSelect = (_registers.Control2 & C64VicIIScanlineComposer.ColumnSelectMask) != 0;
        _border.RasterLineSelect = (_registers.DisplayControl & C64VicIIScanlineComposer.RasterLineSelectMask) != 0;
        _denSet = (_registers.DisplayControl & C64VicIIScanlineComposer.DisplayEnableMask) != 0;
        _xscroll = _registers.Control2 & C64VicIIPixelGenerator.MaxXScroll;
        _mode = C64VicIIAddressGenerator.SelectMode(_registers.DisplayControl, _registers.Control2);
        _borderColor = _registers.BorderColor;
        _background = _registers.Background;
        // Wartości powyżej są tylko stanem początkowym dla ścieżki awaryjnej; każda linia próbkuje własny stan.
        _frameMode = _mode;
        _frameBorderColor = _borderColor;
        _frameBackground = _background;
        _lineStateLine = -1;
        _windowLeft = _geometry.ForwardDistance(_geometry.LineStartDot, C64VicIIBorderGeometry.SequencerLeftDot);
        _windowTop = C64VicIIBorderGeometry.TopComparisonLine(_border.RasterLineSelect);
        _height = C64VicIIBorderGeometry.WindowHeight(_border.RasterLineSelect);
        _visibleHeight = _geometry.OutputHeight(_profile);
        _pixels = AcquirePixels(C64VicIIFrameRenderer.WindowWidth * _height);
        _visiblePixels = AcquireVisiblePixels();
        _spriteSprite = 0;
        _spriteData = 0;
        _spritesVisible = false;
    }

    /// <summary>Samples the registers and sprite state that shape the pixels of one raster line.</summary>
    /// <param name="rasterLine">The line being executed; <see cref="ComposeLine"/> uses the sample taken for it.</param>
    /// <remarks>
    /// Call it after <see cref="LineStateCaptureCycle"/> of the line. When it was not called,
    /// <see cref="ComposeLine"/> samples at the end of the line instead.
    /// </remarks>
    public void CaptureLineState(int rasterLine)
    {
        _xscroll = _registers.Control2 & C64VicIIPixelGenerator.MaxXScroll;
        _mode = C64VicIIAddressGenerator.SelectMode(_registers.DisplayControl, _registers.Control2);
        _borderColor = _registers.BorderColor;
        _background = _registers.Background;
        _spritesVisible = _registers.SpriteEnable != 0;
        if (_spritesVisible)
            _scheduler.BuildSpriteLineLayer(_spriteLayer);
        _lineStateLine = rasterLine;
    }

    private C64VicIIVideoPixel[] AcquirePixels(int length)
    {
        if (_pixelRing.Length == 0)
            return new C64VicIIVideoPixel[length];

        _ringIndex = (_ringIndex + 1) % _pixelRing.Length;
        C64VicIIVideoPixel[]? pixels = _pixelRing[_ringIndex];
        if (pixels is null || pixels.Length != length)
            return _pixelRing[_ringIndex] = new C64VicIIVideoPixel[length];

        // Linie poza oknem lub zasłonięte nie są zapisywane, więc bufor musi zaczynać od czystego stanu.
        Array.Clear(pixels);
        return pixels;
    }

    private C64VicIIVideoPixel[] AcquireVisiblePixels()
    {
        int length = C64VicIIFrameRenderer.VisibleWidth * _visibleHeight;
        if (_visibleRing.Length == 0)
            return new C64VicIIVideoPixel[length];

        _visibleRingIndex = (_visibleRingIndex + 1) % _visibleRing.Length;
        C64VicIIVideoPixel[]? pixels = _visibleRing[_visibleRingIndex];
        if (pixels is null)
            return _visibleRing[_visibleRingIndex] = new C64VicIIVideoPixel[length];

        Array.Clear(pixels);
        return pixels;
    }

    /// <summary>Composes a line whose final scheduler cycle has already completed.</summary>
    /// <param name="rasterLine">The line number reported by that completed cycle.</param>
    public void ComposeLine(int rasterLine)
    {
        if (rasterLine is < 0 or >= C64VicIIPalRasterScheduler.LinesPerFrame)
            throw new ArgumentOutOfRangeException(nameof(rasterLine));

        // The vertical comparison happens in cycle 63, so it sees RSEL and DEN as they are at the end of the line.
        _border.RasterLineSelect = (_registers.DisplayControl & C64VicIIScanlineComposer.RasterLineSelectMask) != 0;
        _denSet = (_registers.DisplayControl & C64VicIIScanlineComposer.DisplayEnableMask) != 0;
        if (_geometry.IsVerticallyBlanked(rasterLine))
        {
            _lineStateLine = -1;
            _border.OnVerticalComparisonInCycle63(rasterLine, _denSet);
            return;
        }

        if (_lineStateLine != rasterLine)
            CaptureLineState(rasterLine);
        _lineStateLine = -1;
        _scheduler.GraphicsLine.Span[.._graphics.Length].CopyTo(_graphics);
        _scheduler.ColorLine.Span[.._colors.Length].CopyTo(_colors);
        _scheduler.MatrixLine.Span[.._matrix.Length].CopyTo(_matrix);
        C64VicIIScanlineComposer.Compose(
            _profile,
            _border,
            rasterLine,
            _denSet,
            _borderColor,
            _mode,
            _graphics,
            _colors,
            _matrix,
            _background,
            _xscroll,
            _linePixels,
            _spritesVisible ? _spriteLayer : [],
            out C64VicIISpriteCollisions collisions);

        _spriteSprite |= collisions.SpriteSprite;
        _spriteData |= collisions.SpriteData;
        _registers.ApplySpriteCollisions(collisions);

        int visibleRow = _profile.Id == C64VicIITimingProfile.Pal6569Id
            ? rasterLine - C64VicIIFrameRenderer.VisibleFirstLine
            : _geometry.VisibleRow(rasterLine, _profile);
        if (visibleRow >= 0 && visibleRow < _visibleHeight)
        {
            int visibleLeft = _profile.Id == C64VicIITimingProfile.Pal6569Id
                ? _windowLeft - ((C64VicIIFrameRenderer.VisibleWidth - C64VicIIFrameRenderer.WindowWidth) / 2)
                : _geometry.VisibleCropStart(C64VicIIFrameRenderer.VisibleWidth);
            _linePixels.AsSpan(visibleLeft, C64VicIIFrameRenderer.VisibleWidth)
                .CopyTo(_visiblePixels.AsSpan(visibleRow * C64VicIIFrameRenderer.VisibleWidth));
        }

        int row = rasterLine - _windowTop;
        if (row is >= 0 && row < _height)
            _linePixels.AsSpan(_windowLeft, C64VicIIFrameRenderer.WindowWidth)
                .CopyTo(_pixels.AsSpan(row * C64VicIIFrameRenderer.WindowWidth));
    }

    /// <summary>Completes a frame from the lines composed since <see cref="BeginFrame"/>.</summary>
    public C64VicIIFrame CompleteFrame() => new(
        C64VicIIFrameRenderer.WindowWidth,
        _height,
        _pixels,
        _frameMode,
        _frameBorderColor,
        _frameBackground,
        _profile.LinesPerFrame,
        visibleHeight: _visibleHeight)
    {
        SpriteSpriteCollisions = _spriteSprite,
        SpriteDataCollisions = _spriteData,
        VisiblePixels = _visiblePixels,
    };
}
