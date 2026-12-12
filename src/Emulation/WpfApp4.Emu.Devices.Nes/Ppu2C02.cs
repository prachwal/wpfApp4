using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// 2C02 (NTSC) / 2C07 (PAL) PPU: dot-by-dot timing, VBlank flag, NMI line, registers $2000-$2007, warm-up, reset versus
/// power on, the decaying data latch, and (task 6) background rendering with the scroll registers v, t, x, w, the
/// $2007 access with its read buffer, and palette RAM, and (task 7) sprites: evaluation into the secondary OAM with the overflow flag and
/// its hardware bug, the pattern fetches of dots 257-320, priority, flips, 8x16 sprites and the sprite 0 hit.
/// Source: nesdev wiki "PPU frame timing", "PPU registers", "NMI", "PPU power up state", "PPU registers#Ignored writes",
/// "PPU scrolling", "PPU rendering", "PPU palettes", "PPU memory map".
/// </summary>
/// <remarks>
/// The PPU keeps its own dot grid: dot <c>n</c> is executed at clock <c>origin + n * PpuDivisor</c>, so PAL (3.2 dots per
/// CPU cycle) needs no fraction. <see cref="Scanline"/> and <see cref="Dot"/> name the dot executed last.
/// </remarks>
public sealed class Ppu2C02 : IMasterClocked
{
    private const int Dots = 341;

    // The skip looks at the rendering state two dots old: a $2001 write needs about that long to reach the pre-render logic.
    // Fixed by 10-even_odd_timing and vbl_nmi_timing/3 together with WritePhase (WritePhase + dots of lag stay constant).
    private const int SkipRenderingBit = 1 << 2;

    private const int VisibleLines = 240;
    private const int Width = 256;

    private readonly int _divisor;
    private readonly int _scanlines;
    private readonly int _preRenderLine;
    private readonly int _vblankLine;
    private readonly bool _oddFrameSkip;
    private readonly long _warmupClocks;
    // The open bus latch is a capacitance and loses a bit after roughly a second (nesdev "PPU registers#Open bus").
    private readonly long _decayClocks;
    private readonly long[] _latchStamp = new long[8];

    private int _renderHistory; // bit n = rendering switched on n dots ago (bit 0: this dot)
    private long _nextDot;
    private long _warmupEnd;
    private int _scanline;
    private int _dot;
    private bool _odd;
    private bool _vblank;
    private bool _suppressVblank;
    private bool _nmiEnable;
    private bool _writeToggle;
    private byte _ctrl;
    private byte _mask;
    private byte _oamAddress;
    private byte _latch;

    // Scroll registers (nesdev "PPU scrolling"): v current VRAM address, t temporary address, fine X. The write toggle is _writeToggle.
    private int _v;
    private int _t;
    private int _fineX;
    private byte _readBuffer;

    // Background pipeline: address of the fetch in flight, the bytes fetched for the next tile, and the four 16-bit shifters
    // (pattern low, pattern high, attribute low, attribute high) packed as lanes of one ulong so a dot shifts them with one
    // operation. Bit 15 - fineX of a lane is the pixel on screen. The shift lets bit 15 of a lane into bit 0 of the next, but
    // the low byte of every lane is replaced on the 8th shift, before such a bit can reach the high byte.
    private int _fetchAddress;
    private byte _ntByte;
    private int _atBits;
    private byte _patLo;
    private ulong _nextTile; // the tile fetched last, laid out like _shift, ready to be loaded into its low bytes
    private ulong _shift;
    private readonly bool _mapperWatchesAddress;
    private readonly bool _mapperWatchesScanline;

    // Sprites (nesdev "PPU sprite evaluation", "PPU OAM"). Dots 1-64 clear the secondary OAM; dots 65-256 copy the sprites that cover the
    // line into it, one byte per two dots (the odd dot reads OAM into _oamCopy, the even one writes it), with the pointer split into
    // n (_evalH, 6 bits) and m (_evalL, 2 bits) like OAMADDR. Dots 257-320 fetch the 8 slots; each slot's 8 pixels go into _spriteLine for the
    // NEXT line the moment its pattern high byte arrives (one byte per x: 0 = transparent, else bit 7 | bit 6 sprite 0 | bit 5 behind the
    // background | palette bits 3-0). The buffer replaces the per-sprite shifters and x counters of the chip.
    private readonly byte[] _secondary = new byte[32];
    private readonly byte[] _spriteLine = new byte[264];
    private bool _spriteLineDirty;
    private byte _oamCopy;
    private int _evalH;
    private int _evalL;
    private int _secAddr;
    private int _overflowBug;
    private bool _inRange;
    private bool _copyDone;
    private bool _sprite0Added;
    private bool _sprite0Visible;
    private int _sprite0Slot;
    private int _spriteCount;
    private bool _spriteHit;
    private bool _spriteOverflow;
    private static readonly byte[] ReverseBits = CreateReverseBits();

    // Palette RAM, 32 bytes of 6 bits; entries $10/$14/$18/$1C are the same cells as $00/$04/$08/$0C and are never stored.
    private readonly byte[] _palette = new byte[32];
    private readonly uint[] _frame = new uint[Width * VisibleLines];
    private readonly uint[] _colors = NesPalette.Table;

    public Ppu2C02(NesRegionTiming timing, INesMapper mapper)
    {
        ArgumentNullException.ThrowIfNull(timing);
        ArgumentNullException.ThrowIfNull(mapper);
        Timing = timing;
        Mapper = mapper;
        _mapperWatchesAddress = mapper.NeedsPpuAddress;
        _mapperWatchesScanline = mapper.NeedsScanline;
        _divisor = timing.PpuDivisor;
        _scanlines = timing.Scanlines;
        _preRenderLine = timing.PreRenderLine;
        _vblankLine = timing.VblankLine;
        _oddFrameSkip = timing.OddFrameDotSkip;
        _warmupClocks = (long)timing.WarmupCpuCycles * timing.CpuDivisor;
        _decayClocks = timing.MasterClockHz;
        PowerOn(0);
    }

    public NesRegionTiming Timing { get; }

    public INesMapper Mapper { get; }

    /// <summary>Master clock the PPU has been run to.</summary>
    public long Clock { get; private set; }

    /// <summary>Master clock at the moment of the last register access.</summary>
    public long AccessClock { get; private set; }

    /// <summary>Scanline of the dot executed last: 0-239 visible, 240 post-render, 241+ VBlank, pre-render last.</summary>
    public int Scanline => _scanline;

    /// <summary>Dot (0-340) of the line, executed last.</summary>
    public int Dot => _dot;

    /// <summary>Number of frames completed since power on.</summary>
    public long FrameCount { get; private set; }

    /// <summary>The NMI output: VBlank flag and NMI enable. The CPU detects the falling edge of /NMI, i.e. this going true.</summary>
    public bool NmiLine { get; private set; }

    /// <summary>The even/odd frame flag; an odd frame is one dot shorter on NTSC when rendering is on.</summary>
    public bool OddFrame => _odd;

    /// <summary>NMI enabled in $2000 bit 7.</summary>
    public bool NmiEnabled => _nmiEnable;

    /// <summary>Background or sprite rendering switched on in $2001 (bits 3 and 4).</summary>
    public bool RenderingEnabled => (_mask & 0x18) != 0;

    /// <summary>Object attribute memory, 256 bytes; it keeps its content over a reset.</summary>
    public byte[] Oam { get; } = new byte[256];

    public byte[] CapturePalette()
    {
        byte[] palette = new byte[32];
        for (int i = 0; i < palette.Length; i++)
        {
            palette[i] = _palette[PaletteIndex(0x3F00 + i)];
        }

        return palette;
    }

    public byte[] CaptureOam() => [.. Oam];

    public byte[] CaptureNametables()
    {
        byte[] nametables = new byte[0x1000];
        for (int i = 0; i < nametables.Length; i++)
        {
            nametables[i] = Mapper.PpuPeek((ushort)(0x2000 + i));
        }

        return nametables;
    }

    public byte[] CapturePatterns()
    {
        byte[] patterns = new byte[0x2000];
        for (int i = 0; i < patterns.Length; i++)
        {
            patterns[i] = Mapper.PpuPeek((ushort)i);
        }

        return patterns;
    }

    /// <summary>OAM DMA ($4014) writes one byte at OAMADDR.</summary>
    public void OamDmaWrite(byte value) => WriteOamData(value);

    /// <summary>The picture: 256 x 240 pixels as ARGB, row by row. Written dot by dot while the frame is drawn.</summary>
    public ReadOnlySpan<uint> Frame => _frame;

    /// <summary>The VRAM address register v (15 bits).</summary>
    public int VramAddress => _v;

    /// <summary>The temporary VRAM address register t (15 bits).</summary>
    public int TempAddress => _t;

    /// <summary>Fine X scroll (0-7).</summary>
    public int FineX => _fineX;

    /// <summary>The shared write toggle w of $2005 and $2006: true after a first write.</summary>
    public bool WriteToggle => _writeToggle;

    /// <summary>Power on: all state is cleared and the dot grid starts <paramref name="phase"/> clocks after <see cref="Clock"/>.</summary>
    public void PowerOn(int phase)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(phase);
        _ctrl = 0;
        _v = 0;
        _t = 0;
        _fineX = 0;
        _readBuffer = 0;
        _shift = 0;
        _nextTile = 0;
        _patLo = 0;
        _ntByte = 0;
        _atBits = 0;
        Array.Clear(_palette);
        Array.Clear(_frame);
        _mask = 0;
        _nmiEnable = false;
        _vblank = false;
        _suppressVblank = false;
        _writeToggle = false;
        _oamAddress = 0;
        _odd = false;
        _scanline = 0;
        _dot = 0;
        FrameCount = 0;
        NmiLine = false;
        Array.Fill(Oam, (byte)0xFF);
        Array.Fill(_secondary, (byte)0xFF);
        Array.Clear(_spriteLine);
        _spriteLineDirty = false;
        _oamCopy = 0xFF;
        _evalH = 0;
        _evalL = 0;
        _secAddr = 0;
        _overflowBug = 0;
        _inRange = false;
        _copyDone = false;
        _sprite0Added = false;
        _sprite0Visible = false;
        _sprite0Slot = 0;
        _spriteCount = 0;
        _spriteHit = false;
        _spriteOverflow = false;
        _nextDot = Clock + phase + _divisor;
        _warmupEnd = Clock + _warmupClocks;
        _latch = 0;
        Array.Clear(_latchStamp);
        _renderHistory = 0;
    }

    /// <summary>
    /// Saves or loads the whole PPU: registers, scroll state, both pipelines, OAM, palette, the frame drawn so far and the dot grid.
    /// The mapper and the region constants stay as they are.
    /// </summary>
    public void SyncState(NesStateIo io)
    {
        long clock = Clock;
        io.Sync(ref clock);
        Clock = clock;
        long accessClock = AccessClock;
        io.Sync(ref accessClock);
        AccessClock = accessClock;
        long frameCount = FrameCount;
        io.Sync(ref frameCount);
        FrameCount = frameCount;
        bool nmiLine = NmiLine;
        io.Sync(ref nmiLine);
        NmiLine = nmiLine;
        io.Sync(_latchStamp);
        io.Sync(ref _renderHistory);
        io.Sync(ref _nextDot);
        io.Sync(ref _warmupEnd);
        io.Sync(ref _scanline);
        io.Sync(ref _dot);
        io.Sync(ref _odd);
        io.Sync(ref _vblank);
        io.Sync(ref _suppressVblank);
        io.Sync(ref _nmiEnable);
        io.Sync(ref _writeToggle);
        io.Sync(ref _ctrl);
        io.Sync(ref _mask);
        io.Sync(ref _oamAddress);
        io.Sync(ref _latch);
        io.Sync(ref _v);
        io.Sync(ref _t);
        io.Sync(ref _fineX);
        io.Sync(ref _readBuffer);
        io.Sync(ref _fetchAddress);
        io.Sync(ref _ntByte);
        io.Sync(ref _atBits);
        io.Sync(ref _patLo);
        io.Sync(ref _nextTile);
        io.Sync(ref _shift);
        io.Sync(Oam);
        io.Sync(_secondary);
        io.Sync(_spriteLine);
        io.Sync(ref _spriteLineDirty);
        io.Sync(ref _oamCopy);
        io.Sync(ref _evalH);
        io.Sync(ref _evalL);
        io.Sync(ref _secAddr);
        io.Sync(ref _overflowBug);
        io.Sync(ref _inRange);
        io.Sync(ref _copyDone);
        io.Sync(ref _sprite0Added);
        io.Sync(ref _sprite0Visible);
        io.Sync(ref _sprite0Slot);
        io.Sync(ref _spriteCount);
        io.Sync(ref _spriteHit);
        io.Sync(ref _spriteOverflow);
        io.Sync(_palette);
        io.Sync(_frame);
    }

    /// <summary>
    /// Reset button: control and mask clear, the write toggle and odd frame flag clear, the warm-up starts again.
    /// OAM, nametable and palette memory, OAM address, the VBlank flag and the dot position are kept (nesdev "PPU power up state").
    /// </summary>
    public void Reset()
    {
        // Scroll t and fine X and the read buffer clear; v is kept (nesdev "PPU power up state").
        _ctrl = 0;
        _t = 0;
        _fineX = 0;
        _readBuffer = 0;
        _mask = 0;
        _nmiEnable = false;
        _writeToggle = false;
        _odd = false; // nesdev "PPU power up state": odd frame flag "no" at power and at reset
        _suppressVblank = false;
        _warmupEnd = Clock + _warmupClocks;
        UpdateNmi();
    }

    // perf-reviewed 2026-12-11: no allocation (0 B over 600 frames with rendering off and on); one StepDot per dot. Task 5 had no
    // render work (its earlier 0.453 ms/frame figure came from a temporary PPU stub, not from this class). Task 6 added the
    // background renderer: the four shifters are lanes of one ulong (one shift per dot), the tile bytes are pre-assembled when the
    // last fetch ends, the mapper's PpuAddressChanged is skipped unless it asks for it (NeedsPpuAddress), and a dot with rendering
    // off takes a short path. Measured with NesPerformanceBenchmarkTests (Release, best of 5 x 120 frames, whole CPU+bus+PPU loop):
    // task 5 PPU 0.632 ms/frame; task 6: 0.87 ms/frame with rendering off (backdrop pixel written per visible dot) and
    // 1.26 ms/frame with the background on; the first version of the renderer measured 1.43 ms/frame with it on. Re-measured
    // three times after the fix round (best 0.87 off / 1.26 on); the first measurement (0.85-1.0 off) was taken while other agents
    // were building and was noisy.
    // Task 7 (sprites) re-reviewed 2026-12-11: still 0 B over 600 frames with 64 sprites on. The sprite evaluation runs on every
    // second dot (one call does the odd dot's OAM read and the even dot's copy, 96 calls per line), the secondary OAM clear is one
    // Array.Fill at dot 64, the sprite fetch dots other than 5-8 do nothing unless the mapper watches the address bus, and the 8
    // pixels of a sprite are plotted once into a per-line byte buffer when its pattern arrives (no per-dot shifters or x counters).
    // Measured with NesPerformanceBenchmarkTests (Release, best of 5 x 120 frames, min of 6 invocations) while other agents were
    // building, so every figure is about 20-30% above the quiet-machine ones of task 6: rendering off 1.00 ms/frame, background on
    // 1.73, background + 64 sprites 2.16. The same build with the sprite evaluation and fetches switched off measured 1.72 for
    // the background-only case, so the always-on cost of the sprite logic with no sprites enabled is within noise. The task 6
    // figures (0.87 off / 1.26 on) were not reproducible on this loaded machine; re-measure on a quiet one.
    // perf-todo: forced blank could fill a whole line at once and a tile could be decoded to 8 pixels per 8 dots instead of one
    // shift per dot; the evaluation could skip dots in bulk while OAM is $FF-filled (64 sprites at y=$FF) once nothing can observe it.
    public void RunTo(long masterClock)
    {
        while (_nextDot <= masterClock)
        {
            StepDot();
            _nextDot += _divisor;
        }

        if (masterClock > Clock)
        {
            Clock = masterClock;
        }
    }

    /// <summary>Register read; <paramref name="register"/> is 0-7 ($2000-$2007 mirrored every 8).</summary>
    public byte ReadRegister(int register)
    {
        AccessClock = Clock;
        switch (register)
        {
            case 2:
            {
                byte status = (byte)((_vblank ? 0x80 : 0) | (_spriteHit ? 0x40 : 0) | (_spriteOverflow ? 0x20 : 0) | (LatchValue() & 0x1F));
                if (_scanline == _vblankLine && _dot == 0)
                {
                    _suppressVblank = true;
                }

                _vblank = false;
                _writeToggle = false;
                UpdateNmi();
                Drive(status, 0xE0);
                return status;
            }

            case 4:
            {
                byte value;
                if ((_mask & 0x18) != 0 && _scanline < VisibleLines)
                {
                    // While the picture is drawn a read returns what the sprite evaluation has on its bus: $FF during the clear of the
                    // secondary OAM, the byte just read from OAM during the evaluation, the secondary OAM byte of the slot being fetched on
                    // dots 257-320 (Y, tile, attribute, then X four times), and its first byte afterwards (nesdev "PPU sprite evaluation").
                    // TODO(stage 2): the value of the other eval dots on a line where rendering was switched on mid-line is approximate.
                    // TODO(stage 2): on the pre-render line with rendering on, this branch is not taken (it needs _scanline < VisibleLines because EvaluateSprites
                    // does not run there), so a $2004 read returns Oam[OAMADDR]; WriteOamData already treats that line as rendering. Hardware
                    // should give $FF on dots 1-64 and the secondary OAM byte on dots 257-320 (nesdev "PPU sprite evaluation"), but the
                    // wiki does not document what the bus holds on dots 65-256 of the pre-render line and no test ROM here reads $2004 there.
                    if (_dot >= 257 && _dot <= 320)
                    {
                        int step = (_dot - 257) & 7;
                        _oamCopy = _secondary[(((_dot - 257) >> 3) * 4) + (step > 3 ? 3 : step)];
                    }

                    // The evaluation works in steps of two dots on the even one; between them (odd dot) the byte read from OAM is on the bus.
                    value = _dot <= 64 && _dot >= 1 ? (byte)0xFF : (_dot >= 65 && _dot <= 255 && (_dot & 1) != 0 ? ReadOam(_oamAddress) : _oamCopy);
                }
                else
                {
                    value = ReadOam(_oamAddress);
                }

                Drive(value, 0xFF);
                return value;
            }

            case 7:
                return ReadData();

            default:
                // Write-only registers return the decaying latch.
                return LatchValue();
        }
    }

    public void WriteRegister(int register, byte value)
    {
        AccessClock = Clock;
        Drive(value, 0xFF);
        bool warmingUp = Clock < _warmupEnd;
        switch (register)
        {
            case 0:
                if (!warmingUp)
                {
                    _ctrl = value;
                    _t = (_t & ~0x0C00) | ((value & 3) << 10);
                    _nmiEnable = (value & 0x80) != 0;
                    UpdateNmi();
                }

                break;
            case 1:
                if (!warmingUp)
                {
                    _mask = value;
                }

                break;
            case 3:
                _oamAddress = value;
                break;
            case 4:
                WriteOamData(value);
                break;
            case 5:
                if (!warmingUp)
                {
                    // nesdev "PPU scrolling#$2005 first write / second write".
                    if (!_writeToggle)
                    {
                        _t = (_t & ~0x001F) | (value >> 3);
                        _fineX = value & 7;
                    }
                    else
                    {
                        _t = (_t & ~0x73E0) | ((value & 7) << 12) | ((value & 0xF8) << 2);
                    }

                    _writeToggle = !_writeToggle;
                }

                break;
            case 6:
                if (!warmingUp)
                {
                    // nesdev "PPU scrolling#$2006 first write / second write"; bit 14 of t is cleared by the first write.
                    // TODO(stage 2: delay of ~3 dots): the copy of t into v happens at once; the chip delays it by a few dots (nesdev "PPU scrolling#Register controls").
                    if (!_writeToggle)
                    {
                        _t = (_t & 0x00FF) | ((value & 0x3F) << 8);
                    }
                    else
                    {
                        _t = (_t & 0x7F00) | value;
                        _v = _t;
                        if (_mapperWatchesAddress)
                        {
                            Mapper.PpuAddressChanged((ushort)(_v & 0x3FFF));
                        }
                    }

                    _writeToggle = !_writeToggle;
                }

                break;
            case 7:
                WriteData(value);
                break;
        }
    }

    /// <summary>The attribute byte of a sprite (offset 2 of every four) has no bits 2-4: they read 0 (nesdev "PPU OAM").</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte ReadOam(int address)
    {
        byte value = Oam[address];
        return (address & 3) == 2 ? (byte)(value & 0xE3) : value;
    }

    /// <summary>
    /// $2004 write and OAM DMA byte. While the picture is drawn (rendering on, visible or pre-render line) nothing is stored and OAMADDR
    /// only bumps by 4, the high six bits (nesdev "PPU registers#OAMDATA").
    /// TODO(stage 2): the OAMADDR corruption of rendering switched off/on and the OAM refresh ("OAM decay") are not modelled.
    /// </summary>
    private void WriteOamData(byte value)
    {
        if ((_mask & 0x18) != 0 && (_scanline < VisibleLines || _scanline == _preRenderLine))
        {
            _oamAddress += 4;
            return;
        }

        Oam[_oamAddress++] = value;
    }

    /// <summary>The PPU memory behind $2007: pattern and nametable space goes to the mapper, $3F00-$3FFF is palette RAM.</summary>
    private byte ReadData()
    {
        int address = _v & 0x3FFF;
        byte result;
        if (address >= 0x3F00)
        {
            // Palette reads are not buffered; bits 7-6 stay on the open bus latch, and greyscale masks the value to $30
            // ("PPU registers#PPUDATA", "PPU palettes"). The buffer is filled from the nametable "under" the palette.
            byte palette = (byte)(_palette[PaletteIndex(address)] & ((_mask & 1) != 0 ? 0x30 : 0x3F));
            result = (byte)((LatchValue() & 0xC0) | palette);
            Drive(palette, 0x3F);
            _readBuffer = Mapper.PpuRead((ushort)(address & 0x2FFF));
        }
        else
        {
            result = _readBuffer;
            _readBuffer = Mapper.PpuRead((ushort)address);
            Drive(result, 0xFF);
        }

        AdvanceAfterDataAccess();
        return result;
    }

    private void WriteData(byte value)
    {
        int address = _v & 0x3FFF;
        if (address >= 0x3F00)
        {
            _palette[PaletteIndex(address)] = (byte)(value & 0x3F);
        }
        else
        {
            Mapper.PpuWrite((ushort)address, value);
        }

        AdvanceAfterDataAccess();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int PaletteIndex(int address)
    {
        int index = address & 0x1F;
        return (index & 0x13) == 0x10 ? index & 0x0F : index;
    }

    private void AdvanceAfterDataAccess()
    {
        if ((_mask & 0x18) != 0 && (_scanline < VisibleLines || _scanline == _preRenderLine))
        {
            // While the picture is drawn v steps coarse X and Y together, whatever the increment bit says (nesdev "PPU scrolling#$2007 reads and writes").
            IncrementCoarseX();
            IncrementY();
        }
        else
        {
            _v = (_v + ((_ctrl & 0x04) != 0 ? 32 : 1)) & 0x7FFF;
        }

        if (_mapperWatchesAddress)
        {
            Mapper.PpuAddressChanged((ushort)(_v & 0x3FFF));
        }
    }

    // nesdev "PPU scrolling#Coarse X increment" and "#Y increment".
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void IncrementCoarseX()
    {
        if ((_v & 0x001F) == 31)
        {
            _v = (_v & ~0x001F) ^ 0x0400;
        }
        else
        {
            _v++;
        }
    }

    private void IncrementY()
    {
        if ((_v & 0x7000) != 0x7000)
        {
            _v += 0x1000;
            return;
        }

        _v &= ~0x7000;
        int y = (_v & 0x03E0) >> 5;
        if (y == 29)
        {
            y = 0;
            _v ^= 0x0800;
        }
        else if (y == 31)
        {
            y = 0;
        }
        else
        {
            y++;
        }

        _v = (_v & ~0x03E0) | (y << 5);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void StepDot()
    {
        _renderHistory = ((_renderHistory << 1) | ((_mask & 0x18) != 0 ? 1 : 0)) & 7;
        if (_dot == 339 && _scanline == _preRenderLine && _odd && _oddFrameSkip && (_renderHistory & SkipRenderingBit) != 0)
        {
            // Odd frame with rendering on: the last dot of the pre-render line is skipped (nesdev "PPU frame timing").
            NextFrame();
        }
        else if (++_dot == Dots)
        {
            _dot = 0;
            if (++_scanline == _scanlines)
            {
                NextFrame();
            }
        }

        if (_dot == 1)
        {
            if (_mapperWatchesScanline)
            {
                Mapper.PpuScanline(_scanline, (_mask & 0x18) != 0 && (_scanline < VisibleLines || _scanline == _preRenderLine));
            }

            if (_scanline == _vblankLine)
            {
                if (_suppressVblank)
                {
                    _suppressVblank = false;
                }
                else
                {
                    _vblank = true;
                    UpdateNmi();
                }
            }
            else if (_scanline == _preRenderLine)
            {
                _vblank = false;
                _spriteHit = false;
                _spriteOverflow = false;
                UpdateNmi();
            }
        }

        if (_scanline < VisibleLines || _scanline == _preRenderLine)
        {
            RenderDot();
        }
    }

    /// <summary>
    /// One dot of a visible or pre-render line: shifters, pixel output, tile fetches and the scroll copies of
    /// nesdev "PPU rendering" and "PPU scrolling", plus the sprite evaluation (dots 1-256) and sprite fetches (dots 257-320).
    /// perf-reviewed 2026-12-12: pre-render dot 64 now clears sprite metadata only when rendering is active; stale secondary OAM survives blanking and feeds pre-render fetches. The 64-sprite benchmark measured 2.983 -> 2.987 ms/frame (best of 5 x 120 frames), 0 B allocations both runs.
    /// </summary>
    private void RenderDot()
    {
        int dot = _dot;
        if ((_mask & 0x18) == 0)
        {
            // Rendering off: only the backdrop colour reaches the screen.
            if (_scanline < VisibleLines && dot >= 1 && dot <= Width)
            {
                _frame[(_scanline * Width) + dot - 1] = BlankPixel();
            }
            else if (dot == 257 && _spriteLineDirty)
            {
                Array.Clear(_spriteLine);
                _spriteLineDirty = false;
            }

            return;
        }

        // The shifters move on dots 2-256 and 322-337; the tile fetched by the group of 8 dots before is loaded
        // into their low byte on dot 9, 17, ... 249 and on 329 and 337 (the two tiles prefetched for the next line).
        if ((dot >= 2 && dot <= 256) || (dot >= 322 && dot <= 337))
        {
            _shift <<= 1;
        }

        if ((dot & 7) == 1 && ((dot >= 9 && dot <= 249) || dot == 329 || dot == 337))
        {
            _shift = (_shift & 0xFF00FF00FF00FF00UL) | _nextTile;
        }

        if (_scanline < VisibleLines && dot >= 1 && dot <= Width)
        {
            _frame[(_scanline * Width) + dot - 1] = ComposePixel(dot - 1);
        }

        if (dot >= 321 || (dot >= 1 && dot <= 256))
        {
            FetchBackground(dot);
            if (dot <= 256 && (dot & 1) == 0 && dot >= 64 && (_scanline < VisibleLines || dot == 64))
            {
                EvaluateSprites(dot);
            }
            else if (dot == 321)
            {
                _oamCopy = _secondary[0]; // the bus holds the first secondary OAM byte while the first background tiles are fetched
            }
        }
        else if (dot >= 257)
        {
            if (dot == 257)
            {
                // Horizontal bits of t into v (coarse X and the nametable bit), every line.
                _v = (_v & ~0x041F) | (_t & 0x041F);
            }

            FetchSprites(dot);
        }

        if (_scanline == _preRenderLine && dot >= 280 && dot <= 304)
        {
            // Vertical bits (fine Y, coarse Y, nametable bit) on the pre-render line.
            _v = (_v & ~0x7BE0) | (_t & 0x7BE0);
        }
    }

    /// <summary>The 8-dot fetch cycle: nametable, attribute, pattern low, pattern high; an address on the odd dot, the read on the even one.</summary>
    private void FetchBackground(int dot)
    {
        switch (dot & 7)
        {
            case 1:
                SetFetchAddress(0x2000 | (_v & 0x0FFF));
                break;
            case 2:
                _ntByte = Mapper.PpuRead((ushort)_fetchAddress);
                break;
            case 3:
                if (dot == 339)
                {
                    SetFetchAddress(0x2000 | (_v & 0x0FFF)); // the unused nametable fetch at the end of the line
                }
                else
                {
                    SetFetchAddress(0x23C0 | (_v & 0x0C00) | ((_v >> 4) & 0x38) | ((_v >> 2) & 0x07));
                }

                break;
            case 4:
            {
                byte attribute = Mapper.PpuRead((ushort)_fetchAddress);
                // Two bits of the attribute byte per 16 x 16 quadrant: bit 1 of coarse X and of coarse Y pick which.
                _atBits = (attribute >> (((_v >> 4) & 4) | (_v & 2))) & 3;
                break;
            }

            case 5:
                SetFetchAddress(((_ctrl & 0x10) << 8) | (_ntByte << 4) | ((_v >> 12) & 7));
                break;
            case 6:
                _patLo = Mapper.PpuRead((ushort)_fetchAddress);
                break;
            case 7:
                SetFetchAddress(_fetchAddress + 8);
                break;
            default:
                byte patternHigh = Mapper.PpuRead((ushort)_fetchAddress);
                _nextTile = _patLo | ((ulong)patternHigh << 16)
                    | ((_atBits & 1) != 0 ? 0xFFUL << 32 : 0) | ((_atBits & 2) != 0 ? 0xFFUL << 48 : 0);
                if (dot <= 256 || dot >= 328)
                {
                    IncrementCoarseX();
                }

                if (dot == 256)
                {
                    IncrementY();
                }

                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SetFetchAddress(int address)
    {
        _fetchAddress = address;
        if (_mapperWatchesAddress)
        {
            Mapper.PpuAddressChanged((ushort)address);
        }
    }

    /// <summary>
    /// ARGB of the pixel at <paramref name="x"/> of the current line (rendering on): the background pixel, the sprite pixel of
    /// <see cref="_spriteLine"/>, their priority, and the sprite 0 hit (both opaque, neither clipped by $2001 bits 1-2, never at x = 255;
    /// nesdev "PPU OAM#Sprite zero hits", "PPU rendering").
    /// </summary>
    private uint ComposePixel(int x)
    {
        int paletteAddress = 0; // backdrop unless a layer has a pixel here
        if ((_mask & 0x08) != 0 && (x >= 8 || (_mask & 0x02) != 0))
        {
            int bit = 15 - _fineX;
            ulong shift = _shift >> bit;
            int pixel = (int)((shift & 1) | ((shift >> 15) & 2));
            if (pixel != 0)
            {
                int palette = (int)(((shift >> 32) & 1) | ((shift >> 47) & 2));
                paletteAddress = (palette << 2) | pixel;
            }
        }

        int sprite = _spriteLine[x];
        if (sprite != 0 && (_mask & 0x10) != 0 && (x >= 8 || (_mask & 0x04) != 0))
        {
            bool backgroundOpaque = (paletteAddress & 3) != 0;
            if ((sprite & 0x40) != 0 && backgroundOpaque && x != 255)
            {
                _spriteHit = true;
            }

            if (!backgroundOpaque || (sprite & 0x20) == 0)
            {
                paletteAddress = 0x10 | (sprite & 0x0F);
            }
        }

        return Color(paletteAddress);
    }

    /// <summary>
    /// One dot (1-256) of a visible line of the sprite evaluation (nesdev "PPU sprite evaluation", "Sprite overflow bug"): the secondary OAM
    /// is cleared on dots 1-64; from dot 65 the odd dot reads a byte of OAM and the even dot compares it as a Y coordinate or copies it.
    /// With the secondary OAM full the PPU keeps looking for a ninth sprite but increments n and m together when the byte is not in range
    /// (the diagonal scan of the hardware bug), and sets the overflow flag when it finds one.
    /// </summary>
    private void EvaluateSprites(int dot)
    {
        // perf: called on even dots only (64, 66, ... 256); one call does the odd dot's OAM read and the even dot's compare or copy.
        if (dot == 64)
        {
            // Dots 1-64 write $FF into the 32 bytes of the secondary OAM; $2004 reads $FF meanwhile (see ReadRegister).
            // TODO(stage 2): rendering switched on after dot 1 still clears all 32 bytes here; the chip clears only the bytes after the switch.
            Array.Fill(_secondary, (byte)0xFF);
            _oamCopy = 0xFF;
            if (_scanline == _preRenderLine)
            {
                _sprite0Added = false;
                _sprite0Visible = false;
                _sprite0Slot = 0;
                _spriteCount = 0;
            }

            return;
        }

        if (dot == 66)
        {
            _sprite0Added = false;
            _inRange = false;
            _secAddr = 0;
            _overflowBug = 0;
            _copyDone = false;
            _evalH = (_oamAddress >> 2) & 0x3F;
            _evalL = _oamAddress & 3;
        }

        _oamCopy = ReadOam(_oamAddress);
        if (_copyDone)
        {
            _evalH = (_evalH + 1) & 0x3F;
            if (_secAddr >= 0x20)
            {
                _oamCopy = _secondary[_secAddr & 0x1F];
            }
        }
        else
        {
            int height = (_ctrl & 0x20) != 0 ? 16 : 8;
            if (!_inRange && _scanline >= _oamCopy && _scanline < _oamCopy + height)
            {
                _inRange = true;
            }

            if (_secAddr < 0x20)
            {
                _secondary[_secAddr] = _oamCopy;
                if (_inRange)
                {
                    _evalL++;
                    _secAddr++;
                    if (_evalH == 0)
                    {
                        _sprite0Added = true;
                        _sprite0Slot = (_secAddr - 1) >> 2;
                    }

                    // The test is on the secondary address, not on m: that is what the chip does when OAMADDR was not a multiple of 4.
                    if ((_secAddr & 3) == 0)
                    {
                        _inRange = false;
                        _evalL = 0;
                        _evalH = (_evalH + 1) & 0x3F;
                        _copyDone = _evalH == 0;
                    }
                }
                else
                {
                    _evalH = (_evalH + 1) & 0x3F;
                    _copyDone = _evalH == 0;
                }
            }
            else
            {
                // Secondary OAM full: the write turns into a read of it.
                _oamCopy = _secondary[_secAddr & 0x1F];
                if (_inRange)
                {
                    _spriteOverflow = true;
                    if (++_evalL == 4)
                    {
                        _evalH = (_evalH + 1) & 0x3F;
                        _evalL = 0;
                    }

                    // After flagging, the chip realigns to m = 0 once it has read the rest of this "sprite" (3 more reads).
                    if (_overflowBug == 0)
                    {
                        _overflowBug = 3;
                    }
                    else if (--_overflowBug == 0)
                    {
                        _inRange = false;
                        _evalL = 0;
                    }
                }
                else
                {
                    // Not in range: the hardware bug increments both n and m.
                    _evalH = (_evalH + 1) & 0x3F;
                    _evalL = (_evalL + 1) & 3;
                    _copyDone = _evalH == 0;
                }
            }
        }

        _oamAddress = (byte)((_evalL & 3) | (_evalH << 2));
        if (dot == 256)
        {
            _sprite0Visible = _sprite0Added;
            _spriteCount = _secAddr >> 2;
        }
    }

    /// <summary>
    /// One dot (257-320) of a sprite fetch, 8 slots of 8 dots: two garbage nametable fetches, then the pattern low and high byte (address on
    /// dots 5 and 7, read on 6 and 8, like the background). Unused slots fetch tile $FF (the address the 2C02 puts on the bus, which an MMC3
    /// counts) and are transparent. OAMADDR is held at 0 throughout. If rendering was off across the pre-render clear interval, stale secondary OAM can feed line 0's sprite fetches; on NTSC the fetch row uses scanline 5 (261 &amp; $FF).
    /// TODO(stage 2): the two garbage nametable reads are announced on the address bus but not read from the mapper (no side effect in stage 1).
    /// </summary>
    private void FetchSprites(int dot)
    {
        if (dot == 257 || dot == 320)
        {
            // OAMADDR is forced to 0 on every dot of 257-320; setting it on the first and the last gives the same value afterwards
            // (a $2004 write bump or a $2003 write inside the window is overwritten by the next dot on the chip, by dot 320 here).
            _oamAddress = 0;
        }

        if (dot == 257)
        {
            if (_spriteLineDirty)
            {
                Array.Clear(_spriteLine);
                _spriteLineDirty = false;
            }
        }

        int slot = (dot - 257) >> 3;
        switch (dot & 7)
        {
            case 1:
            case 3:
                if (_mapperWatchesAddress)
                {
                    SetFetchAddress(0x2000 | (_v & 0x0FFF));
                }

                break;
            case 5:
                SetFetchAddress(SpritePatternAddress(slot));
                break;
            case 6:
                _patLo = Mapper.PpuReadSprite((ushort)_fetchAddress);
                break;
            case 7:
                SetFetchAddress(_fetchAddress + 8);
                break;
            case 0:
            {
                byte patternHigh = Mapper.PpuReadSprite((ushort)_fetchAddress);
                if (slot < _spriteCount)
                {
                    PlotSprite(slot, _patLo, patternHigh);
                }

                break;
            }
        }
    }

    /// <summary>Address of the pattern low byte of a slot for the next line: tile and row from the secondary OAM, flipped vertically, 8x8 or 8x16.</summary>
    private int SpritePatternAddress(int slot)
    {
        bool large = (_ctrl & 0x20) != 0;
        int tile = 0xFF;
        int row = 0;
        if (slot < _spriteCount)
        {
            int offset = slot * 4;
            tile = _secondary[offset + 1];
            int mask = large ? 15 : 7;
            row = (_scanline - _secondary[offset]) & mask;
            if ((_secondary[offset + 2] & 0x80) != 0)
            {
                row ^= mask;
            }
        }

        // 8x16: the low bit of the tile number picks the pattern table, bit 3 of the row picks the lower tile of the pair.
        return large
            ? ((tile & 1) << 12) | ((tile & 0xFE) << 4) | ((row & 8) << 1) | (row & 7)
            : ((_ctrl & 0x08) << 9) | (tile << 4) | row;
    }

    /// <summary>Writes the 8 pixels of a fetched sprite into <see cref="_spriteLine"/>; the lower slot keeps a pixel both want.</summary>
    private void PlotSprite(int slot, byte low, byte high)
    {
        int offset = slot * 4;
        int attribute = _secondary[offset + 2];
        int x = _secondary[offset + 3];
        if ((attribute & 0x40) != 0)
        {
            low = ReverseBits[low];
            high = ReverseBits[high];
        }

        bool isSprite0 = _sprite0Visible && slot == _sprite0Slot;
        int flags = 0x80 | ((attribute & 3) << 2) | ((attribute & 0x20) != 0 ? 0x20 : 0);
        for (int i = 0; i < 8 && x + i < 256; i++)
        {
            int bit = 7 - i;
            int pixel = ((low >> bit) & 1) | (((high >> bit) & 1) << 1);
            if (pixel == 0)
            {
                continue;
            }

            if (_spriteLine[x + i] == 0)
            {
                _spriteLine[x + i] = (byte)(flags | pixel | (isSprite0 ? 0x40 : 0));
            }
            else if (isSprite0)
            {
                _spriteLine[x + i] |= 0x40;
            }

            _spriteLineDirty = true;
        }
    }

    private static byte[] CreateReverseBits()
    {
        var table = new byte[256];
        for (int value = 0; value < 256; value++)
        {
            int reversed = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                reversed |= ((value >> bit) & 1) << (7 - bit);
            }

            table[value] = (byte)reversed;
        }

        return table;
    }

    /// <summary>ARGB of the screen with rendering off: the backdrop colour, or the palette entry v points at when it is in $3F00-$3FFF
    /// (nesdev "PPU palettes#The background palette hack").</summary>
    private uint BlankPixel() => Color((_v & 0x3F00) == 0x3F00 ? PaletteIndex(_v) : 0);

    // Greyscale (bit 0) keeps only the grey column of the colour ($30 mask); emphasis (bits 7-5) picks one of 8 tables of 64.
    // TODO(stage 2): on the PAL 2C07 the red and green emphasis bits are swapped (nesdev "PPU registers#PPUMASK"); not modelled.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint Color(int paletteAddress) =>
        _colors[((_mask & 0xE0) << 1) | (_palette[paletteAddress] & (0x3F ^ ((_mask & 1) * 0x0F)))];

    private void NextFrame()
    {
        _scanline = 0;
        _dot = 0;
        _odd = !_odd;
        FrameCount++;
    }

    private void UpdateNmi() => NmiLine = _vblank && _nmiEnable;

    /// <summary>Latch value with the bits that have not been refreshed for the decay time dropped to 0.</summary>
    private byte LatchValue()
    {
        byte value = _latch;
        if (value != 0)
        {
            for (int bit = 0; bit < 8; bit++)
            {
                if ((value & (1 << bit)) != 0 && Clock - _latchStamp[bit] >= _decayClocks)
                {
                    value &= (byte)~(1 << bit);
                }
            }

            _latch = value;
        }

        return value;
    }

    /// <summary>The PPU (or the CPU, on a write) drives the bits of <paramref name="mask"/> of the latch to <paramref name="value"/>.</summary>
    private void Drive(byte value, byte mask)
    {
        byte kept = mask == 0xFF ? (byte)0 : (byte)(LatchValue() & ~mask);
        _latch = (byte)(kept | (value & mask));
        for (int bit = 0; bit < 8; bit++)
        {
            if ((mask & (1 << bit)) != 0)
            {
                _latchStamp[bit] = Clock;
            }
        }
    }
}
