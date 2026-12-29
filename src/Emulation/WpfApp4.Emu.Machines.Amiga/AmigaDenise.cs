using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Denise state. The registers after the first six are optional so a save state from before the display window and
/// fetch registers existed loads with the reset values; the picture then is the 640x256 of that time, which the renderer accepts
/// (a HiRes one with the HiRes fetch window, see <see cref="AmigaDenise.Restore"/>). The sprites are optional too (see <see cref="AmigaSpriteSnapshot"/>).
/// </summary>
public sealed record AmigaDeniseSnapshot(ushort[] Colors, uint[] BitplanePointers, uint[] Frame, ushort Bplcon0, short Bpl1Mod, short Bpl2Mod,
    ushort DiwStrt = 0x2C81, ushort DiwStop = 0x2CC1, ushort DdfStrt = 0x38, ushort DdfStop = 0xD0, ushort Bplcon1 = 0, ushort Bplcon2 = 0,
    AmigaSpriteSnapshot? Sprites = null, bool? VerticalWindowOpen = null,
    uint[]? AgaPalette = null, ushort Bplcon3 = 0x0C00, bool IsAga = false,
    uint[]? ExtraBitplanePointers = null, ushort Bplcon4 = 0x0011, ushort Fmode = 0, ushort DiwHigh = 0, ushort Clxcon2 = 0);

/// <summary>
/// OCS indexed-color bitplane renderer (Amiga Hardware Reference Manual, Denise and display windows). Raster-register changes take
/// effect at line boundaries. The frame holds two rows per picture line. An interlaced line is drawn to the row of its field; a
/// non-interlaced line is drawn to its even row only, and the odd row is copied from it when the frame is read.
/// The sprites and collisions are in AmigaDenise.Sprites.cs.
/// </summary>
public sealed partial class AmigaDenise
{
    private const int Width = AmigaProfile.Width;
    private const int PalVerticalBlankLines = 25; // Amiga Hardware Reference Manual, Vertical Blanking Interrupt
    private const ushort HiresBit = 0x8000, HomodBit = 0x0800, DblPlayfieldBit = 0x0400, ShresBit = 0x0040, LaceBit = 0x0004, Pf2PriorityBit = 0x0040;
    private const ushort DefaultDiwStrt = 0x2C81, DefaultDiwStop = 0x2CC1, DefaultDdfStrt = 0x38, DefaultDdfStop = 0xD0, DefaultBplcon3 = 0x0C00, DefaultBplcon4 = 0x0011;

    private enum Mode : byte { Plain, Dual, Ham, Ehb, Ham8 }

    private readonly ushort[] _colors = new ushort[32];
    private readonly uint[] _argb = Black(256); // 0-255 the AGA palette (0-31 on OCS/ECS)
    private readonly uint[] _ehbArgb = Black(64); // 0-31 mirrored; 32-63 half-brightness (EHB)
    private readonly uint[] _bitplanePointers = new uint[8];
    private readonly uint[] _frame = new uint[AmigaProfile.Width * AmigaProfile.Height];
    private readonly bool[] _singleRow = new bool[AmigaProfile.PictureLines]; // drawn without LACE, odd row not copied yet
    // The plane bits of each pixel (not frame dot), with 8 spare bytes on both sides.
    private readonly byte[] _pixels = new byte[AmigaProfile.Width + 16];
    private ushort _bplcon0, _bplcon1, _bplcon2, _bplcon3 = DefaultBplcon3, _bplcon4 = DefaultBplcon4, _fmode, _diwHigh;
    private ushort _diwStrt = DefaultDiwStrt, _diwStop = DefaultDiwStop, _ddfStrt = DefaultDdfStrt, _ddfStop = DefaultDdfStop;
    private bool _diwHighStartValid, _diwHighStopValid;
    private bool? _verticalWindowOpen;
    private bool? _lineInitialWindowOpen;
    // The fetch window as the hardware uses it: DDFSTRT/DDFSTOP bits 1-0 ignored, start in $18-$D8, stop at most $D8.
    private int _fetchStartReg = 0x38, _fetchWordsLores = 20, _fetchWordsHires = 40, _fetchWordsShres = 80; // the defaults DDFSTRT $38, DDFSTOP $D0
    private short _bpl1Mod, _bpl2Mod;

    // A bitplane byte as eight pixel bytes of 0 or 1, the leftmost pixel (bit 7) in the lowest byte.
    private static readonly ulong[] Spread = SpreadBits();
    // Dual playfield: the palette index of each six-bit plane value, with PF1 in front and with PF2 in front.
    private static readonly byte[] DualPf1Front = DualIndices(false), DualPf2Front = DualIndices(true);
    // AGA 8-plane dual playfield: PF2OF offset table (BPLCON3 bits 12..10) and 4-bit playfield extraction tables.
    private static readonly byte[] Pf2Offsets = [0, 2, 4, 8, 16, 32, 64, 128];
    private static readonly byte[] DualPf1_8 = BuildDualExtract(0), DualPf2_8 = BuildDualExtract(1);
    // HAM: the bits of the held colour that stay, by the two control bits (palette, blue, red, green).
    private static readonly uint[] HamKeep = [0, 0xFFFF_FF00, 0xFF00_FFFF, 0xFFFF_00FF];
    // HAM8: the bits of the held colour that stay, keeping the two LSBs (palette, blue, red, green).
    private static readonly uint[] Ham8Keep = [0, 0xFFFF_FF03, 0xFF03_FFFF, 0xFFFF_03FF];
    private static readonly int[] ZeroOriginCols = new int[8];

    // Intra-scanline state used only while Copper is stepping through a visible line.
    private readonly uint[] _lineRenderPointers = new uint[8];
    private readonly int[] _linePlaneOriginCol = new int[8];
    private bool _inScanline;
    private int _lineRow;
    private int _lineBeam;
    private int _lineOutputStart;
    private bool _lineInWindow;
    private int _lineDrawnDot;
    private bool _linePointersCaptured;
    private bool _linePointersAdvanced;
    private byte _lineActivePlanesMask;
    private int _lineBitplaneSlots;
    private uint _lineHamHeld;

    // Reading the frame completes the rows that were drawn once and not yet doubled, so every consumer sees both rows.
    public ReadOnlySpan<uint> Frame { get { CompleteFrame(); return _frame; } }

    public ushort Bplcon0 => _bplcon0;
    public ushort Bplcon3 => _bplcon3;
    public ushort Bplcon4 => _bplcon4;
    public ushort Fmode => _fmode;
    public ushort DiwHigh => _diwHigh;
    public ushort Clxcon2 => _clxcon2;
    internal bool IsEcs { get; set; }
    internal bool IsAga { get; set; }
    internal int FetchStartSlot => _fetchStartReg;
    internal int FetchWordsLores => _fetchWordsLores;
    internal int LastLineBitplaneDmaSlots { get; private set; }
    internal int LastLineSpriteDmaSlots { get; private set; }
    private uint BorderColor => IsAga && (_bplcon3 & 0x0020) != 0 ? 0xFF00_0000u : _argb[0];
    private int BplFetchMultiplier => IsAga ? ((_fmode & 3) switch { 0 => 1, 3 => 4, _ => 2 }) : 1;

    // A picture line is marked when it is drawn without LACE and cleared once its odd row is copied.
    private void CompleteFrame()
    {
        for (int row = 0; row < AmigaProfile.PictureLines; row++)
            if (_singleRow[row]) CopyEvenRow(row);
    }

    private void CopyEvenRow(int row)
    {
        _frame.AsSpan(2 * row * Width, Width).CopyTo(_frame.AsSpan((2 * row + 1) * Width, Width));
        _singleRow[row] = false;
    }

    public void WriteRegister(ushort offset, ushort value)
    {
        if (offset >= 0x180 && offset <= 0x1BE && (offset & 1) == 0) { WritePaletteRegister((offset - 0x180) >> 1, (ushort)(value & 0x0FFF)); return; }
        switch (offset)
        {
            case 0x08E:
                _diwStrt = value;
                _diwHighStartValid = false;
                if (_inScanline) { _verticalWindowOpen = _lineInitialWindowOpen; _lineInWindow = EvaluateVerticalWindow(_lineBeam); }
                return;
            case 0x090:
                _diwStop = value;
                _diwHighStopValid = false;
                if (_inScanline) { _verticalWindowOpen = _lineInitialWindowOpen; _lineInWindow = EvaluateVerticalWindow(_lineBeam); }
                return;
            case 0x1E4:
                if (IsAga)
                {
                    _diwHigh = value;
                    _diwHighStartValid = true;
                    _diwHighStopValid = true;
                    if (_inScanline) { _verticalWindowOpen = _lineInitialWindowOpen; _lineInWindow = EvaluateVerticalWindow(_lineBeam); }
                }
                return;
            case 0x092:
                {
                    bool refresh = CommitActivePlanesForTimingChange();
                    _ddfStrt = value;
                    UpdateFetchWords();
                    if (refresh) RefreshActivePlaneOrigins();
                    return;
                }
            case 0x094:
                {
                    bool refresh = CommitActivePlanesForTimingChange();
                    _ddfStop = value;
                    UpdateFetchWords();
                    if (refresh) RefreshActivePlaneOrigins();
                    return;
                }
            case 0x100:
                if (((_bplcon0 ^ value) & (HiresBit | ShresBit)) != 0 && CommitActivePlanesForTimingChange())
                {
                    _bplcon0 = value;
                    RefreshActivePlaneOrigins();
                }
                else
                {
                    _bplcon0 = value;
                }
                return;
            case 0x102: _bplcon1 = value; return;
            case 0x104: _bplcon2 = value; return;
            case 0x106:
                if (IsAga)
                {
                    if (((_bplcon3 ^ value) & 0x00C0) != 0) _spritesDirty = true;
                    _bplcon3 = value;
                }
                return;
            case 0x108: _bpl1Mod = (short)(value & 0xFFFE); return;
            case 0x10A: _bpl2Mod = (short)(value & 0xFFFE); return;
            case 0x10C:
                if (IsAga)
                {
                    _bplcon4 = value;
                    _spritesDirty = true;
                }
                return;
            case 0x10E:
                if (IsAga) WriteClxcon2(value);
                return;
            case 0x1FC:
                if (IsAga)
                {
                    bool refresh = CommitActivePlanesForTimingChange();
                    _fmode = value;
                    _spritesDirty = true;
                    UpdateFetchWords();
                    if (refresh) RefreshActivePlaneOrigins();
                }
                return;
            case 0x098: WriteClxcon(value); return;
        }
        if (offset is >= 0x120 and <= 0x17E && (offset & 1) == 0) { WriteSpriteRegister(offset, value); return; }
        if (offset is >= 0x0E0 and <= 0x0FE && (offset & 1) == 0)
        {
            int plane = (offset - 0x0E0) >> 2;
            bool high = ((offset - 0x0E0) & 2) == 0;
            int maxPlanes = IsAga ? 8 : 6;
            if (plane < maxPlanes)
            {
                if (high)
                {
                    if (_inScanline && !_linePointersAdvanced && !_linePointersCaptured)
                        EnsureLinePointersCaptured();
                    _bitplanePointers[plane] = (_bitplanePointers[plane] & 0x0000FFFF) | ((uint)value << 16);
                    if (_inScanline && !_linePointersAdvanced && _linePointersCaptured && _lineDrawnDot > 0)
                    {
                        bool hires = IsShres(_bplcon0) || (_bplcon0 & HiresBit) != 0;
                        _linePlaneOriginCol[plane] = CurrentSegmentOriginCol(hires, FetchWords(hires) * 2, _lineDrawnDot);
                        _lineRenderPointers[plane] = _bitplanePointers[plane];
                    }
                }
                else
                {
                    _bitplanePointers[plane] = (_bitplanePointers[plane] & 0xFFFF0000) | (uint)(value & 0xFFFE);
                    if (_inScanline && !_linePointersAdvanced && _linePointersCaptured)
                    {
                        bool hires = IsShres(_bplcon0) || (_bplcon0 & HiresBit) != 0;
                        _linePlaneOriginCol[plane] = CurrentSegmentOriginCol(hires, FetchWords(hires) * 2, _lineDrawnDot);
                        _lineRenderPointers[plane] = _bitplanePointers[plane];
                    }
                }
            }
        }
    }

    /// <summary>
    /// Draws one picture line and advances the bitplane pointers. <paramref name="row"/> is the beam line minus
    /// <see cref="AmigaProfile.FirstVisibleLine"/>: rows outside 0..<see cref="AmigaProfile.PictureLines"/> are not drawn but still
    /// advance the pointers when the vertical display window is open and PAL vertical blank has ended.
    /// </summary>
    // perf-reviewed 2026-12-09: sample the vertical DIW latch and PAL blanking once per line.
    // Release best-of-5, ms per 3 frames: LoRes 1 plane 0.488 -> 0.488, LoRes 5 planes 0.662 -> 0.664,
    // HiRes 4 planes 1.060 -> 1.047, 0 B. Odd rows are still copied only when the frame is read without LACE.
    public void RenderScanline(ReadOnlySpan<byte> chipRam, int row, bool bitplaneDma = true, bool longField = true, bool spriteDma = false)
    {
        int beam = row + AmigaProfile.FirstVisibleLine;
        bool inWindow = UpdateVerticalWindowAndSprites(chipRam, beam, spriteDma);
        DecodeControl(_bplcon0, bitplaneDma, out bool hires, out Mode mode, out int planes);
        int words = FetchWords(hires);
        bool fetching = inWindow && planes > 0 && beam >= PalVerticalBlankLines;
        int mult = BplFetchMultiplier;
        LastLineBitplaneDmaSlots = fetching ? planes * (words / mult) : 0;
        if ((uint)row < AmigaProfile.PictureLines) DrawPictureRow(chipRam, row, hires, mode, planes, words, fetching, longField, inWindow);
        if (fetching) AdvancePointers(planes, words * 2);
    }

    internal void BeginScanline(ReadOnlySpan<byte> chipRam, int row, bool bitplaneDma, bool longField, bool spriteDma)
    {
        int beam = row + AmigaProfile.FirstVisibleLine;
        _lineInitialWindowOpen = _verticalWindowOpen;
        _lineInWindow = UpdateVerticalWindowAndSprites(chipRam, beam, spriteDma);
        _inScanline = true;
        _lineRow = row;
        _lineBeam = beam;
        _lineDrawnDot = 0;
        _linePointersCaptured = false;
        _linePointersAdvanced = false;
        _lineActivePlanesMask = 0;
        _lineBitplaneSlots = 0;
        _lineHamHeld = _argb[0];

        if ((uint)row < AmigaProfile.PictureLines)
        {
            bool lace = (_bplcon0 & LaceBit) != 0;
            if (lace && _singleRow[row]) CopyEvenRow(row);
            _lineOutputStart = (lace ? (longField ? 2 * row : 2 * row + 1) : 2 * row) * Width;
            _singleRow[row] = !lace;
        }
    }

    internal void FlushForCopperWrite(ReadOnlySpan<byte> chipRam, int copperHorizontal, bool bitplaneDma)
    {
        if (!_inScanline || _lineBeam < PalVerticalBlankLines) return;
        int targetDot = Math.Clamp(copperHorizontal * 4 - 258, 0, Width);
        if (targetDot > _lineDrawnDot)
        {
            EnsureLinePointersCaptured();
            RenderSegment(chipRam, _lineDrawnDot, targetDot, bitplaneDma);
            _lineDrawnDot = targetDot;
        }
        int fetchEndH = FetchEndHorizontal();
        if (!_linePointersAdvanced && copperHorizontal >= fetchEndH)
        {
            EnsureLinePointersCaptured();
            CommitLineBitplanePointers(bitplaneDma);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int FetchEndHorizontal()
    {
        bool shres = IsShres(_bplcon0);
        bool hires = shres || (_bplcon0 & HiresBit) != 0;
        int mult = BplFetchMultiplier;
        int words = FetchWords(hires);
        int blocks = Math.Max(1, words / mult);
        int blockClocks = (shres ? 2 : hires ? 4 : 8) * mult;
        return Math.Min(_fetchStartReg + (blocks - 1) * blockClocks + Math.Min(blockClocks, 8), 0xE1);
    }

    // OCS Agnus DMA slot arbitration (HRM Chapter 6): Copper uses even colour-clock slots (2 per MOVE/SKIP).
    // Inside DDFSTRT..DDFSTOP, 5-plane LoRes claims 1/4 even slots, 6-plane LoRes or 3-plane HiRes claims 2/4,
    // and 4-plane HiRes claims all 4/4 even slots, delaying Copper instructions accordingly.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int AdvanceCopperHorizontal(int line, int horizontal, int evenSlotsNeeded, bool bitplaneDma)
    {
        if (!bitplaneDma || !_lineInWindow || line < PalVerticalBlankLines)
            return horizontal + (evenSlotsNeeded << 1);

        bool shres = IsShres(_bplcon0);
        bool hires = shres || (_bplcon0 & HiresBit) != 0;
        int planes = ((_bplcon0 >> 12) & 7) | (IsAga && (_bplcon0 & 0x0010) != 0 ? 8 : 0);
        if (IsAga)
        {
            if (planes > 8) planes = 8;
        }
        else
        {
            if (planes > 6) planes = 6;
            if (hires && planes > 4) planes = 4;
        }

        int mult = BplFetchMultiplier;
        int load = mult > 1 ? (planes + mult - 1) / mult : planes;
        // Bitmask of which of the 4 even slots (0, 2, 4, 6) inside each 8-clock fetch block are claimed by bitplane DMA.
        int blockedMask = hires
            ? load switch { 3 => 0b0101, >= 4 => 0b1111, _ => 0 }
            : load switch { 5 => 0b0100, >= 6 => 0b1010, _ => 0 };
        if (blockedMask == 0)
            return horizontal + (evenSlotsNeeded << 1);

        int winStart = _fetchStartReg;
        int winEnd = Math.Min(FetchEndHorizontal() + 1, 0xE2);
        int h = horizontal;
        int remaining = evenSlotsNeeded;
        while (remaining > 0)
        {
            if (h >= winStart && h < winEnd)
            {
                if (blockedMask == 0b1111)
                {
                    h = winEnd;
                    continue;
                }
                int slotInBlock = ((h - winStart) >> 1) & 3;
                if (((blockedMask >> slotInBlock) & 1) != 0)
                {
                    h += 2;
                    continue;
                }
            }
            h += 2;
            remaining--;
        }
        return h;
    }

    internal void EndScanline(ReadOnlySpan<byte> chipRam, bool bitplaneDma)
    {
        if (!_inScanline) return;
        if (_lineDrawnDot == 0 && !_linePointersAdvanced)
        {
            DecodeControl(_bplcon0, bitplaneDma, out bool hires, out Mode mode, out int planes);
            int words = FetchWords(hires);
            bool fetching = _lineInWindow && planes > 0 && _lineBeam >= PalVerticalBlankLines;
            LastLineBitplaneDmaSlots = fetching ? planes * (words / BplFetchMultiplier) : 0;
            if ((uint)_lineRow < AmigaProfile.PictureLines)
                DrawFullLine(chipRam, _frame.AsSpan(_lineOutputStart, Width), hires, mode, planes, words, fetching, _lineInWindow);
            if (fetching) AdvancePointers(planes, words * 2);
            _inScanline = false;
            return;
        }

        if (_lineDrawnDot < Width)
        {
            RenderSegment(chipRam, _lineDrawnDot, Width, bitplaneDma);
            _lineDrawnDot = Width;
        }
        if (!_linePointersAdvanced) CommitLineBitplanePointers(bitplaneDma);
        LastLineBitplaneDmaSlots = _lineBitplaneSlots;
        _inScanline = false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EnsureLinePointersCaptured()
    {
        if (_linePointersCaptured) return;
        _bitplanePointers.CopyTo(_lineRenderPointers, 0);
        Array.Clear(_linePlaneOriginCol);
        _linePointersCaptured = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool EvaluateVerticalWindow(int beam)
    {
        int verticalStart = (_diwStrt >> 8) & 0xFF;
        if (_diwHighStartValid) verticalStart |= (_diwHigh & 0x0007) << 8;
        int verticalStop = (_diwStop >> 8) & 0xFF;
        if (_diwHighStopValid) verticalStop |= _diwHigh & 0x0700;
        else verticalStop |= (_diwStop & 0x8000) == 0 ? 0x100 : 0; // V8 is not V7
        // The OCS stop and vertical blank start take priority over a simultaneous start match.
        if (beam == 0 || beam == verticalStop) _verticalWindowOpen = false;
        else if (beam == verticalStart) _verticalWindowOpen = true;
        // A legacy save or a standalone render may begin without the earlier raster lines.
        return _verticalWindowOpen ??= beam >= verticalStart && (beam < verticalStop || verticalStop < verticalStart);
    }

    private bool CommitActivePlanesForTimingChange()
    {
        if (!_inScanline || _linePointersAdvanced || !_linePointersCaptured) return false;
        bool oldHires = IsShres(_bplcon0) || (_bplcon0 & HiresBit) != 0;
        int oldOrigin = CurrentSegmentOriginCol(oldHires, FetchWords(oldHires) * 2, _lineDrawnDot);
        for (int plane = 0; plane < 8; plane++)
        {
            if (((_lineActivePlanesMask >> plane) & 1) == 0) continue;
            _bitplanePointers[plane] = unchecked(_bitplanePointers[plane] + (uint)(oldOrigin - _linePlaneOriginCol[plane]));
            _lineRenderPointers[plane] = _bitplanePointers[plane];
        }
        return true;
    }

    private void RefreshActivePlaneOrigins()
    {
        bool newHires = IsShres(_bplcon0) || (_bplcon0 & HiresBit) != 0;
        int newOrigin = CurrentSegmentOriginCol(newHires, FetchWords(newHires) * 2, _lineDrawnDot);
        for (int plane = 0; plane < 8; plane++)
        {
            if (((_lineActivePlanesMask >> plane) & 1) != 0)
                _linePlaneOriginCol[plane] = newOrigin;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool UpdateVerticalWindowAndSprites(ReadOnlySpan<byte> chipRam, int beam, bool spriteDma)
    {
        LastLineSpriteDmaSlots = 0;
        bool inWindow = EvaluateVerticalWindow(beam);
        // perf-reviewed 2026-12-08: the sprite list is only visited when it starts (line 25) or has entries; otherwise one compare.
        if (beam == SpriteListStartLine || (beam > SpriteListStartLine && spriteDma && _listMask != 0)) SpriteListLine(chipRam, beam, spriteDma);
        return inWindow;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsShres(ushort control) => (IsEcs || IsAga) && (control & ShresBit) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void DecodeControl(ushort control, bool bitplaneDma, out bool hires, out Mode mode, out int planes)
    {
        bool shres = IsShres(control);
        hires = shres || (control & HiresBit) != 0;
        planes = ((control >> 12) & 7) | (IsAga && (control & 0x0010) != 0 ? 8 : 0);
        if (IsAga)
        {
            if (planes > 8) planes = 8;
        }
        else
        {
            if (planes > 6) planes = 6;
            if (shres && planes > 2) planes = 2;
            else if (hires && planes > 4) planes = 4;
        }
        bool dual = (control & DblPlayfieldBit) != 0, homod = (control & HomodBit) != 0;
        bool killEhb = IsAga && (_bplcon2 & 0x0200) != 0;
        mode = dual ? Mode.Dual
            : IsAga && homod && planes == 8 ? Mode.Ham8
            : !hires && homod && planes >= 5 ? Mode.Ham
            : !hires && !homod && planes == 6 && !killEhb ? Mode.Ehb
            : Mode.Plain;
        if (!bitplaneDma) planes = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int RawFetchStartDot(bool hires)
    {
        int leadLoresPixels = hires && BplFetchMultiplier == 1 ? 9 : 17;
        return (_fetchStartReg * 2 + leadLoresPixels - 0x81) * 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int FetchBlockDots(bool hires) => 16 * BplFetchMultiplier * (hires ? 1 : 2);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int EffectiveFetchStartDot(bool hires, int delayDots)
    {
        int raw = RawFetchStartDot(hires);
        return raw + ((delayDots - raw) & (FetchBlockDots(hires) - 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int CurrentSegmentOriginCol(bool hires, int bytes, int dot)
    {
        if (dot <= 0) return 0;
        int delta = dot - RawFetchStartDot(hires);
        if (delta <= 0) return 0;
        int blockDots = FetchBlockDots(hires);
        int bytesPerBlock = (IsShres(_bplcon0) ? 4 : 2) * BplFetchMultiplier;
        int col = (delta / blockDots) * bytesPerBlock;
        return Math.Min(col, bytes);
    }

    private void CommitLineBitplanePointers(bool bitplaneDma)
    {
        _linePointersAdvanced = true;
        DecodeControl(_bplcon0, bitplaneDma, out bool hires, out _, out int planes);
        int words = FetchWords(hires);
        int totalBytes = words * 2;
        bool fetching = _lineInWindow && planes > 0 && _lineBeam >= PalVerticalBlankLines;
        if (fetching)
        {
            for (int plane = 0; plane < planes; plane++)
            {
                int origin = ((_lineActivePlanesMask >> plane) & 1) != 0
                    ? _linePlaneOriginCol[plane]
                    : CurrentSegmentOriginCol(hires, totalBytes, _lineDrawnDot);
                int advance = totalBytes - origin;
                _bitplanePointers[plane] = unchecked(_bitplanePointers[plane] + (uint)(advance + ((plane & 1) == 0 ? _bpl1Mod : _bpl2Mod)));
            }
            _lineBitplaneSlots = Math.Max(_lineBitplaneSlots, planes * (words / BplFetchMultiplier));
        }
        _lineActivePlanesMask = 0;
    }

    public AmigaDeniseSnapshot Capture()
    {
        CompleteFrame();
        uint[] basePointers = new uint[6];
        Array.Copy(_bitplanePointers, basePointers, 6);
        uint[]? extraPointers = IsAga ? [_bitplanePointers[6], _bitplanePointers[7]] : null;
        return new((ushort[])_colors.Clone(), basePointers, (uint[])_frame.Clone(), _bplcon0, _bpl1Mod, _bpl2Mod,
            _diwStrt, _diwStop, _ddfStrt, _ddfStop, _bplcon1, _bplcon2, CaptureSprites(), _verticalWindowOpen,
            IsAga ? (uint[])_argb.Clone() : null, _bplcon3, IsAga,
            extraPointers, _bplcon4, _fmode, _diwHigh, _clxcon2);
    }

    public void Restore(AmigaDeniseSnapshot s)
    {
        // A frame of picture lines only is the 640x256 frame from before interlace: each line is copied to both of its rows.
        bool wholeFrame = s.Frame.Length == _frame.Length;
        bool pictureOnly = s.Frame.Length == Width * AmigaProfile.PictureLines;
        if (s.Colors.Length != _colors.Length || s.BitplanePointers.Length != 6 || (!wholeFrame && !pictureOnly))
            throw new ArgumentException("Invalid Denise snapshot.", nameof(s));
        IsAga = s.IsAga;
        _bplcon3 = s.Bplcon3;
        _bplcon4 = s.Bplcon4;
        _fmode = s.Fmode;
        _diwHigh = s.DiwHigh;
        _diwHighStartValid = s.DiwHigh != 0;
        _diwHighStopValid = s.DiwHigh != 0;
        _clxcon2 = s.Clxcon2;
        Array.Fill(_argb, 0xFF00_0000);
        for (int i = 0; i < _colors.Length; i++) SetPalette(i, s.Colors[i]);
        if (s.AgaPalette is { Length: 256 } agaPalette)
        {
            agaPalette.CopyTo(_argb, 0);
            for (int i = 0; i < 32; i++)
            {
                uint c = _argb[i];
                _ehbArgb[i] = c;
                _ehbArgb[i + 32] = 0xFF00_0000u | ((c >> 1) & 0x007F_7F7Fu);
            }
        }
        s.BitplanePointers.CopyTo(_bitplanePointers, 0);
        if (s.ExtraBitplanePointers is { Length: 2 } extra)
        {
            extra.CopyTo(_bitplanePointers, 6);
        }
        else
        {
            _bitplanePointers[6] = 0;
            _bitplanePointers[7] = 0;
        }
        if (wholeFrame) s.Frame.CopyTo(_frame, 0);
        else
            for (int row = 0; row < AmigaProfile.PictureLines; row++)
            {
                ReadOnlySpan<uint> source = s.Frame.AsSpan(row * Width, Width);
                source.CopyTo(_frame.AsSpan(2 * row * Width, Width));
                source.CopyTo(_frame.AsSpan((2 * row + 1) * Width, Width));
            }
        Array.Clear(_singleRow); // the restored frame has both rows of every line
        _bplcon0 = s.Bplcon0; _bpl1Mod = s.Bpl1Mod; _bpl2Mod = s.Bpl2Mod;
        _diwStrt = s.DiwStrt; _diwStop = s.DiwStop; _ddfStrt = s.DdfStrt; _ddfStop = s.DdfStop; _bplcon1 = s.Bplcon1; _bplcon2 = s.Bplcon2;
        _verticalWindowOpen = s.VerticalWindowOpen;
        _inScanline = false; _lineDrawnDot = 0; _linePointersCaptured = false; _linePointersAdvanced = false; _lineActivePlanesMask = 0;
        if (s.Sprites is null) ResetSprites(); else RestoreSprites(s.Sprites);
        UpdateCollisionMasks();
        // A save state from before the fetch registers existed was a HiRes picture only with the HiRes fetch window, $3C/$D4.
        if (pictureOnly && (s.Bplcon0 & HiresBit) != 0) { _ddfStrt = 0x3C; _ddfStop = 0xD4; }
        UpdateFetchWords();
    }

    public void Reset()
    {
        Array.Clear(_colors); Array.Fill(_argb, 0xFF00_0000); Array.Fill(_ehbArgb, 0xFF00_0000); Array.Clear(_bitplanePointers); Array.Clear(_frame); Array.Clear(_singleRow);
        _bplcon0 = _bplcon1 = _bplcon2 = _fmode = _diwHigh = _clxcon2 = 0; _bplcon3 = DefaultBplcon3; _bplcon4 = DefaultBplcon4; _bpl1Mod = _bpl2Mod = 0;
        _diwStrt = DefaultDiwStrt; _diwStop = DefaultDiwStop; _ddfStrt = DefaultDdfStrt; _ddfStop = DefaultDdfStop;
        _diwHighStartValid = _diwHighStopValid = false;
        _verticalWindowOpen = null;
        _inScanline = false; _lineDrawnDot = 0; _linePointersCaptured = false; _linePointersAdvanced = false; _lineActivePlanesMask = 0;
        LastLineBitplaneDmaSlots = 0;
        LastLineSpriteDmaSlots = 0;
        ResetSprites();
        UpdateFetchWords();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void DrawPictureRow(ReadOnlySpan<byte> chipRam, int row, bool hires, Mode mode, int planes, int words, bool fetching, bool longField, bool inWindow)
    {
        bool lace = (_bplcon0 & LaceBit) != 0;
        // A field drawn over a row that still waits for its copy: the copy first, so the other field keeps a complete picture.
        if (lace && _singleRow[row]) CopyEvenRow(row);
        int first = lace ? (longField ? 2 * row : 2 * row + 1) : 2 * row;
        Span<uint> output = _frame.AsSpan(first * Width, Width);
        DrawFullLine(chipRam, output, hires, mode, planes, words, fetching, inWindow);
        _singleRow[row] = !lace;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void DrawFullLine(ReadOnlySpan<byte> chipRam, Span<uint> output, bool hires, Mode mode, int planes, int words, bool fetching, bool inWindow)
    {
        if (fetching)
        {
            uint hamHeld = _argb[0];
            DrawLineSegment(chipRam, output, hires, mode, planes, words, 0, Width, _bitplanePointers, ZeroOriginCols, ref hamHeld);
        }
        else output.Fill(BorderColor);
        // Sprites or a pending CLXDAT bit 0 only: with neither, the picture line costs these two field tests.
        if (inWindow && (_armedMask != 0 || (_clxdat & 1) == 0))
        {
            DisplayWindowDots(out int left, out int right);
            SpritesAndCollisions(output, hires, mode, fetching, left, right);
        }
    }

    private void RenderSegment(ReadOnlySpan<byte> chipRam, int startDot, int endDot, bool bitplaneDma)
    {
        DecodeControl(_bplcon0, bitplaneDma, out bool hires, out Mode mode, out int planes);
        int words = FetchWords(hires);
        int bytes = words * 2;
        bool fetching = _lineInWindow && planes > 0 && _lineBeam >= PalVerticalBlankLines;
        int effectivePlanes = fetching ? planes : 0;

        if (!_linePointersAdvanced)
        {
            int origin = CurrentSegmentOriginCol(hires, bytes, startDot);
            for (int plane = 0; plane < 8; plane++)
            {
                bool shouldBeActive = plane < effectivePlanes;
                bool wasActive = ((_lineActivePlanesMask >> plane) & 1) != 0;
                if (shouldBeActive && !wasActive)
                {
                    _linePlaneOriginCol[plane] = origin;
                    _lineActivePlanesMask |= (byte)(1 << plane);
                }
                else if (!shouldBeActive && wasActive)
                {
                    _bitplanePointers[plane] = unchecked(_bitplanePointers[plane] + (uint)(origin - _linePlaneOriginCol[plane]));
                    _lineRenderPointers[plane] = _bitplanePointers[plane];
                    _lineActivePlanesMask &= (byte)~(1 << plane);
                }
            }
            if (fetching) _lineBitplaneSlots = Math.Max(_lineBitplaneSlots, planes * (words / BplFetchMultiplier));
        }

        if ((uint)_lineRow >= AmigaProfile.PictureLines) return;

        Span<uint> output = _frame.AsSpan(_lineOutputStart, Width);
        if (fetching)
        {
            if (startDot == 0) _lineHamHeld = _argb[0];
            DrawLineSegment(chipRam, output, hires, mode, planes, words, startDot, endDot, _lineRenderPointers, _linePlaneOriginCol, ref _lineHamHeld);
            if (mode != Mode.Ham && mode != Mode.Ham8) _lineHamHeld = output[endDot - 1];
        }
        else
        {
            output[startDot..endDot].Fill(BorderColor);
            _lineHamHeld = _argb[0];
        }

        if (_lineInWindow && (_armedMask != 0 || (_clxdat & 1) == 0))
        {
            DisplayWindowDots(out int diwLeft, out int diwRight);
            int segLeft = Math.Max(diwLeft, startDot);
            int segRight = Math.Min(diwRight, endDot);
            if (segLeft < segRight) SpritesAndCollisions(output, hires, mode, fetching, segLeft, segRight);
        }
    }

    private void DrawLineSegment(ReadOnlySpan<byte> chipRam, Span<uint> output, bool hires, Mode mode, int planes, int words,
        int startDot, int endDot, uint[] pointers, int[] originCols, ref uint hamHeld)
    {
        int bytes = words * 2;
        int unit = hires ? 1 : 2; // frame dots per pixel: a HiRes pixel is one dot, a LoRes pixel two

        DrawPlanes(chipRam, output, hires, mode, planes, bytes, unit, startDot, endDot, pointers, originCols, ref hamHeld);
        DisplayWindowDots(out int left, out int right);
        if (startDot < left)
        {
            int clipEnd = Math.Min(endDot, left);
            output[startDot..clipEnd].Fill(BorderColor);
        }
        if (endDot > right)
        {
            int clipStart = Math.Max(startDot, right);
            output[clipStart..endDot].Fill(BorderColor);
        }
    }

    // Scroll (BPLCON1: odd planes by the low nibble + PF1H5..4 on AGA, even planes by the high nibble + PF2H5..4 on AGA),
    // any display window, dual playfield (6/8-plane), HAM, HAM8, and EHB.
    // perf-reviewed 2026-12-27: unified single-pass and mid-scanline segmented DrawPlanes with 0 B heap allocations;
    // Release best-of-5 / 3 frames: LoRes 5p 0.709 -> 0.674 ms, HAM 6p 0.873 -> 0.784 ms, EHB 6p 0.752 -> 0.690 ms, Dual 4p 0.697 -> 0.636 ms, 0 B.
    private void DrawPlanes(ReadOnlySpan<byte> chipRam, Span<uint> output, bool hires, Mode mode, int planes, int bytes, int unit,
        int startDot, int endDot, uint[] pointers, int[] originCols, ref uint hamHeld)
    {
        int mask = chipRam.Length - 1;
        int startPixel = startDot / unit;
        int endPixel = (endDot + unit - 1) / unit;
        Span<byte> buffer = _pixels;
        if (startDot == 0 && endDot == Width) buffer.Clear();
        else buffer.Slice(8 + startPixel, endPixel - startPixel).Clear();
        // A scroll unit is 2 HiRes dots in both resolutions (Hardware Reference Manual: BPLCON1 scrolls in steps of 2 HiRes pixels).
        // In HiRes on OCS/ECS only the low three bits of each nibble act (8-15 repeat 0-7); AGA adds PF1H5..4 (bits 11..10) and PF2H5..4 (bits 15..14).
        int scroll0 = (_bplcon1 & 0xF) | (IsAga ? ((_bplcon1 >> 6) & 0x30) : 0);
        int scroll1 = ((_bplcon1 >> 4) & 0xF) | (IsAga ? ((_bplcon1 >> 10) & 0x30) : 0);
        if (!IsAga && hires) { scroll0 &= 0x7; scroll1 &= 0x7; }
        int delayDots0 = (scroll0 << 1) | (IsAga && hires ? ((_bplcon1 >> 9) & 1) : 0);
        int delayDots1 = (scroll1 << 1) | (IsAga && hires ? ((_bplcon1 >> 13) & 1) : 0);
        int firstGroupStart = EffectiveFetchStartDot(hires, delayDots0) / unit;
        int secondGroupStart = EffectiveFetchStartDot(hires, delayDots1) / unit;
        if (IsShres(_bplcon0))
        {
            for (int group = 0; group < 2; group++) // odd planes (1, 3, 5, 7), then even planes (2, 4, 6, 8)
            {
                int start = group == 0 ? firstGroupStart : secondGroupStart;
                // In SuperHiRes each bitplane byte covers 4 output HiRes dots (2:1 horizontal sampling).
                int first = Math.Max(0, (startPixel - start) >> 2), end = Math.Min(bytes, (endPixel - start + 3) >> 2);
                for (int column = first; column < end; column++)
                {
                    uint four = 0;
                    for (int plane = group; plane < planes; plane += 2)
                    {
                        int relCol = column - originCols[plane];
                        if (relCol >= 0)
                        {
                            byte b = chipRam[(int)(pointers[plane] + (uint)relCol) & mask];
                            uint sampled = (uint)(((b >> 7) & 1) | (((b >> 5) & 1) << 8) | (((b >> 3) & 1) << 16) | (((b >> 1) & 1) << 24));
                            four |= sampled << plane;
                        }
                    }
                    Span<byte> target = buffer.Slice(start + column * 4 + 8, 4);
                    BinaryPrimitives.WriteUInt32LittleEndian(target, BinaryPrimitives.ReadUInt32LittleEndian(target) | four);
                }
            }
        }
        else
        {
            for (int group = 0; group < 2; group++) // odd planes (1, 3, 5, 7), then even planes (2, 4, 6, 8)
            {
                int start = group == 0 ? firstGroupStart : secondGroupStart;
                // Only the bytes that touch the segment: their first pixel is in startPixel-7..endPixel-1.
                int first = Math.Max(0, (startPixel - start) >> 3), end = Math.Min(bytes, (endPixel - start + 7) >> 3);
                for (int column = first; column < end; column++)
                {
                    ulong eight = 0;
                    for (int plane = group; plane < planes; plane += 2)
                    {
                        int relCol = column - originCols[plane];
                        if (relCol >= 0)
                            eight |= Spread[chipRam[(int)(pointers[plane] + (uint)relCol) & mask]] << plane;
                    }
                    Span<byte> target = buffer.Slice(start + column * 8 + 8, 8);
                    BinaryPrimitives.WriteUInt64LittleEndian(target, BinaryPrimitives.ReadUInt64LittleEndian(target) | eight);
                }
            }
        }

        ReadOnlySpan<byte> pixels = buffer.Slice(8 + startPixel, endPixel - startPixel);
        Span<ulong> pairs = MemoryMarshal.Cast<uint, ulong>(output); // a LoRes pixel is two equal frame dots
        bool alignedLores = ((startDot | endDot) & 1) == 0;
        byte bplam = IsAga ? (byte)(_bplcon4 >> 8) : (byte)0;
        Span<uint> table = stackalloc uint[64];
        scoped ReadOnlySpan<uint> colors = mode == Mode.Ehb ? _ehbArgb : _argb; // EHB reads mirrored 0-31 and half-brightness 32-63
        if (mode == Mode.Ham8)
        {
            uint held = hamHeld;
            uint[] keep = Ham8Keep;
            if (startDot == 0 && Math.Min(firstGroupStart, secondGroupStart) < 0)
            {
                int prerollStart = Math.Min(firstGroupStart, secondGroupStart);
                for (int x = prerollStart; x < 0; x++)
                {
                    int value = 0;
                    for (int group = 0; group < 2; group++)
                    {
                        int start = group == 0 ? firstGroupStart : secondGroupStart;
                        int sourceX = x - start;
                        if ((uint)sourceX >= (uint)(bytes * 8)) continue;
                        int column = sourceX >> 3, shift = 7 - (sourceX & 7);
                        for (int plane = group; plane < planes; plane += 2)
                        {
                            int relCol = column - originCols[plane];
                            if (relCol >= 0)
                                value |= ((chipRam[(int)(pointers[plane] + (uint)relCol) & mask] >> shift) & 1) << plane;
                        }
                    }
                    int ctrl = value >> 6;
                    int data = value & 0x3F;
                    held = ctrl switch
                    {
                        0 => _argb[data ^ bplam],
                        1 => (held & keep[1]) | ((uint)data << 2),
                        2 => (held & keep[2]) | ((uint)data << 18),
                        _ => (held & keep[3]) | ((uint)data << 10)
                    };
                }
            }
            if (hires)
            {
                for (int x = 0; x < pixels.Length; x++)
                {
                    int value = pixels[x];
                    int ctrl = value >> 6;
                    int data = value & 0x3F;
                    held = ctrl switch
                    {
                        0 => _argb[data ^ bplam],
                        1 => (held & 0xFFFF_FF03u) | ((uint)data << 2),
                        2 => (held & 0xFF03_FFFFu) | ((uint)data << 18),
                        _ => (held & 0xFFFF_03FFu) | ((uint)data << 10)
                    };
                    output[startPixel + x] = held;
                }
            }
            else if (alignedLores)
            {
                for (int x = 0; x < pixels.Length; x++)
                {
                    int value = pixels[x];
                    int ctrl = value >> 6;
                    int data = value & 0x3F;
                    held = ctrl switch
                    {
                        0 => _argb[data ^ bplam],
                        1 => (held & 0xFFFF_FF03u) | ((uint)data << 2),
                        2 => (held & 0xFF03_FFFFu) | ((uint)data << 18),
                        _ => (held & 0xFFFF_03FFu) | ((uint)data << 10)
                    };
                    pairs[startPixel + x] = held | ((ulong)held << 32);
                }
            }
            else
            {
                for (int x = 0; x < pixels.Length; x++)
                {
                    int value = pixels[x];
                    int ctrl = value >> 6;
                    int data = value & 0x3F;
                    held = ctrl switch
                    {
                        0 => _argb[data ^ bplam],
                        1 => (held & 0xFFFF_FF03u) | ((uint)data << 2),
                        2 => (held & 0xFF03_FFFFu) | ((uint)data << 18),
                        _ => (held & 0xFFFF_03FFu) | ((uint)data << 10)
                    };
                    int dot = (startPixel + x) * 2;
                    if (dot >= startDot && dot < endDot) output[dot] = held;
                    if (dot + 1 >= startDot && dot + 1 < endDot) output[dot + 1] = held;
                }
            }
            hamHeld = held;
            return;
        }
        if (mode == Mode.Ham)
        {
            // Hold-and-modify: bits 5-4 choose the palette entry or which component of the held colour the four data bits replace.
            _argb.AsSpan(0, 16).CopyTo(table);
            for (uint data = 0; data < 16; data++)
            {
                table[16 + (int)data] = data * 0x11;       // blue
                table[32 + (int)data] = data * 0x11_0000;  // red
                table[48 + (int)data] = data * 0x1100;     // green
            }
            uint held = hamHeld;
            uint[] keep = HamKeep;
            if (startDot == 0 && Math.Min(firstGroupStart, secondGroupStart) < 0)
            {
                int prerollStart = Math.Min(firstGroupStart, secondGroupStart);
                for (int x = prerollStart; x < 0; x++)
                {
                    int value = 0;
                    for (int group = 0; group < 2; group++)
                    {
                        int start = group == 0 ? firstGroupStart : secondGroupStart;
                        int sourceX = x - start;
                        if ((uint)sourceX >= (uint)(bytes * 8)) continue;
                        int column = sourceX >> 3, shift = 7 - (sourceX & 7);
                        for (int plane = group; plane < planes; plane += 2)
                        {
                            int relCol = column - originCols[plane];
                            if (relCol >= 0)
                                value |= ((chipRam[(int)(pointers[plane] + (uint)relCol) & mask] >> shift) & 1) << plane;
                        }
                    }
                    held = (held & keep[value >> 4]) | table[value];
                }
            }
            if (alignedLores)
            {
                for (int x = 0; x < pixels.Length; x++) // HAM is LoRes only
                {
                    int value = pixels[x];
                    held = (held & keep[value >> 4]) | table[value];
                    pairs[startPixel + x] = held | ((ulong)held << 32);
                }
            }
            else
            {
                for (int x = 0; x < pixels.Length; x++)
                {
                    int value = pixels[x];
                    held = (held & keep[value >> 4]) | table[value];
                    int dot = (startPixel + x) * 2;
                    if (dot >= startDot && dot < endDot) output[dot] = held;
                    if (dot + 1 >= startDot && dot + 1 < endDot) output[dot + 1] = held;
                }
            }
            hamHeld = held;
            return;
        }
        if (mode == Mode.Dual)
        {
            if (IsAga && (planes > 6 || ((_bplcon3 >> 10) & 7) != 3 || bplam != 0))
            {
                bool pf2Front = (_bplcon2 & Pf2PriorityBit) != 0;
                int pf2Offset = Pf2Offsets[(_bplcon3 >> 10) & 7];
                Span<uint> dualTable = stackalloc uint[256];
                byte[] pf1Table = DualPf1_8, pf2Table = DualPf2_8;
                int maxVal = planes > 6 ? 256 : 64;
                for (int value = 0; value < maxVal; value++)
                {
                    int pf1 = pf1Table[value];
                    int pf2 = pf2Table[value];
                    int idx = pf2 != 0 && (pf2Front || pf1 == 0) ? (pf2Offset + pf2) & 0xFF : pf1;
                    dualTable[value] = _argb[idx ^ bplam];
                }
                if (hires)
                    for (int x = 0; x < pixels.Length; x++) output[startPixel + x] = dualTable[pixels[x]];
                else if (alignedLores)
                    for (int x = 0; x < pixels.Length; x++)
                    {
                        ulong color = dualTable[pixels[x]];
                        pairs[startPixel + x] = color | (color << 32);
                    }
                else
                    for (int x = 0; x < pixels.Length; x++)
                    {
                        uint color = dualTable[pixels[x]];
                        int dot = (startPixel + x) * 2;
                        if (dot >= startDot && dot < endDot) output[dot] = color;
                        if (dot + 1 >= startDot && dot + 1 < endDot) output[dot + 1] = color;
                    }
                return;
            }
            byte[] indices = (_bplcon2 & Pf2PriorityBit) != 0 ? DualPf2Front : DualPf1Front;
            for (int value = 0; value < 64; value++) table[value] = _argb[indices[value]];
            colors = table;
        }
        if (bplam == 0 || mode == Mode.Ehb)
        {
            if (hires)
                for (int x = 0; x < pixels.Length; x++) output[startPixel + x] = colors[pixels[x]];
            else if (alignedLores)
                for (int x = 0; x < pixels.Length; x++)
                {
                    ulong color = colors[pixels[x]];
                    pairs[startPixel + x] = color | (color << 32);
                }
            else
                for (int x = 0; x < pixels.Length; x++)
                {
                    uint color = colors[pixels[x]];
                    int dot = (startPixel + x) * 2;
                    if (dot >= startDot && dot < endDot) output[dot] = color;
                    if (dot + 1 >= startDot && dot + 1 < endDot) output[dot + 1] = color;
                }
        }
        else
        {
            if (hires)
                for (int x = 0; x < pixels.Length; x++) output[startPixel + x] = colors[pixels[x] ^ bplam];
            else if (alignedLores)
                for (int x = 0; x < pixels.Length; x++)
                {
                    ulong color = colors[pixels[x] ^ bplam];
                    pairs[startPixel + x] = color | (color << 32);
                }
            else
                for (int x = 0; x < pixels.Length; x++)
                {
                    uint color = colors[pixels[x] ^ bplam];
                    int dot = (startPixel + x) * 2;
                    if (dot >= startDot && dot < endDot) output[dot] = color;
                    if (dot + 1 >= startDot && dot + 1 < endDot) output[dot + 1] = color;
                }
        }
    }

    // The fetch works in whole 8-colour-clock units: DDFSTRT/DDFSTOP bits 1-0 are ignored, the start is kept in $18-$D8 and the stop
    // at most $D8 (a stop before the start means $D8). LoRes words = (stop - start + 7) / 8 + 1; HiRes is twice that. Worked out when
    // the registers change rather than on every line.
    private void UpdateFetchWords()
    {
        int start = Math.Clamp(_ddfStrt & 0xFC, 0x18, 0xD8);
        int stop = Math.Min(_ddfStop & 0xFC, 0xD8);
        if (stop < start) stop = 0xD8;
        _fetchStartReg = start;
        int mult = BplFetchMultiplier;
        int gap = stop - start;
        if (mult == 1)
        {
            _fetchWordsLores = (gap + 7) / 8 + 1;
            _fetchWordsHires = 2 * _fetchWordsLores;
            _fetchWordsShres = 4 * _fetchWordsLores;
        }
        else
        {
            int loresStep = 8 * mult;
            int hiresStep = 4 * mult;
            int shresStep = 2 * mult;
            _fetchWordsLores = ((gap + loresStep - 1) / loresStep + 1) * mult;
            _fetchWordsHires = ((gap + hiresStep - 1) / hiresStep + 1) * mult;
            _fetchWordsShres = ((gap + shresStep - 1) / shresStep + 1) * mult;
        }
    }

    private int FetchWords(bool hires) => IsShres(_bplcon0) ? _fetchWordsShres : hires ? _fetchWordsHires : _fetchWordsLores;

    private void AdvancePointers(int planes, int bytes)
    {
        for (int plane = 0; plane < planes; plane++)
            _bitplanePointers[plane] = unchecked(_bitplanePointers[plane] + (uint)(bytes + ((plane & 1) == 0 ? _bpl1Mod : _bpl2Mod)));
    }

    private void WritePaletteRegister(int regIndex, ushort color)
    {
        if (!IsAga)
        {
            SetPalette(regIndex, color);
            return;
        }
        int bank = (_bplcon3 >> 13) & 7;
        int index = (bank << 5) | regIndex;
        bool loct = (_bplcon3 & 0x0200) != 0;
        if (!loct)
        {
            _argb[index] = ToArgb(color);
            if (bank == 0) _colors[regIndex] = color;
        }
        else
        {
            uint r4 = (uint)((color >> 8) & 0xF);
            uint g4 = (uint)((color >> 4) & 0xF);
            uint b4 = (uint)(color & 0xF);
            _argb[index] = (_argb[index] & 0xFFF0_F0F0u) | (r4 << 16) | (g4 << 8) | b4;
        }
        if (index < 32)
        {
            uint c = _argb[index];
            _ehbArgb[index] = c;
            _ehbArgb[index + 32] = 0xFF00_0000u | ((c >> 1) & 0x007F_7F7Fu);
        }
    }

    private void SetPalette(int index, ushort color)
    {
        _colors[index] = color;
        uint argb = ToArgb(color);
        _argb[index] = argb;
        _ehbArgb[index] = argb;
        _ehbArgb[index + 32] = ToArgbHalf(color);
    }

    private static uint[] Black(int size)
    {
        uint[] palette = new uint[size];
        Array.Fill(palette, 0xFF00_0000);
        return palette;
    }

    private static ulong[] SpreadBits()
    {
        ulong[] table = new ulong[256];
        for (int value = 0; value < 256; value++)
            for (int pixel = 0; pixel < 8; pixel++)
                table[value] |= (ulong)((value >> (7 - pixel)) & 1) << (8 * pixel);
        return table;
    }

    // PF1 is planes 1, 3, 5 and uses colours 1-7; PF2 is planes 2, 4, 6 and uses colours 9-15. A transparent (0) value shows the
    // other playfield, both transparent shows COLOR00.
    private static byte[] DualIndices(bool pf2Front)
    {
        byte[] table = new byte[64];
        for (int value = 0; value < 64; value++)
        {
            int pf1 = (value & 1) | ((value >> 1) & 2) | ((value >> 2) & 4);
            int pf2 = ((value >> 1) & 1) | ((value >> 2) & 2) | ((value >> 3) & 4);
            table[value] = (byte)(pf2 != 0 && (pf2Front || pf1 == 0) ? 8 + pf2 : pf1);
        }
        return table;
    }

    private static byte[] BuildDualExtract(int shift)
    {
        byte[] table = new byte[256];
        for (int value = 0; value < 256; value++)
        {
            table[value] = (byte)(((value >> shift) & 1)
                | (((value >> (shift + 2)) & 1) << 1)
                | (((value >> (shift + 4)) & 1) << 2)
                | (((value >> (shift + 6)) & 1) << 3));
        }
        return table;
    }

    private static uint ToArgb(ushort color)
    {
        uint r = (uint)((color >> 8) & 0xF) * 17, g = (uint)((color >> 4) & 0xF) * 17, b = (uint)(color & 0xF) * 17;
        return 0xFF00_0000 | (r << 16) | (g << 8) | b;
    }

    private static uint ToArgbHalf(ushort color)
    {
        uint r = (uint)((color >> 8) & 0xF) >> 1, g = (uint)((color >> 4) & 0xF) >> 1, b = (uint)(color & 0xF) >> 1;
        return 0xFF00_0000 | (r * 17 << 16) | (g * 17 << 8) | (b * 17);
    }
}
