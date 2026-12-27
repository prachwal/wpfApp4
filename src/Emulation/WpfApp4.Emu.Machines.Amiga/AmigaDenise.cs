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
    AmigaSpriteSnapshot? Sprites = null, bool? VerticalWindowOpen = null);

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
    private const ushort HiresBit = 0x8000, HomodBit = 0x0800, DblPlayfieldBit = 0x0400, LaceBit = 0x0004, Pf2PriorityBit = 0x0040;
    private const ushort DefaultDiwStrt = 0x2C81, DefaultDiwStop = 0x2CC1, DefaultDdfStrt = 0x38, DefaultDdfStop = 0xD0;

    private enum Mode : byte { Plain, Dual, Ham, Ehb }

    private readonly ushort[] _colors = new ushort[32];
    private readonly uint[] _argb = Black(); // 0-31 the palette; 32-63 the same entries at half brightness (EHB)
    private readonly uint[] _bitplanePointers = new uint[6];
    private readonly uint[] _frame = new uint[AmigaProfile.Width * AmigaProfile.Height];
    private readonly bool[] _singleRow = new bool[AmigaProfile.PictureLines]; // drawn without LACE, odd row not copied yet
    // The plane bits of each pixel (not frame dot), with 8 spare bytes on both sides.
    private readonly byte[] _pixels = new byte[AmigaProfile.Width + 16];
    private ushort _bplcon0, _bplcon1, _bplcon2;
    private ushort _diwStrt = DefaultDiwStrt, _diwStop = DefaultDiwStop, _ddfStrt = DefaultDdfStrt, _ddfStop = DefaultDdfStop;
    private bool? _verticalWindowOpen;
    // The fetch window as the hardware uses it: DDFSTRT/DDFSTOP bits 1-0 ignored, start in $18-$D8, stop at most $D8.
    private int _fetchStartReg = 0x38, _fetchWordsLores = 20, _fetchWordsHires = 40; // the defaults DDFSTRT $38, DDFSTOP $D0
    private short _bpl1Mod, _bpl2Mod;

    // A bitplane byte as eight pixel bytes of 0 or 1, the leftmost pixel (bit 7) in the lowest byte.
    private static readonly ulong[] Spread = SpreadBits();
    // Dual playfield: the palette index of each six-bit plane value, with PF1 in front and with PF2 in front.
    private static readonly byte[] DualPf1Front = DualIndices(false), DualPf2Front = DualIndices(true);
    // HAM: the bits of the held colour that stay, by the two control bits (palette, blue, red, green).
    private static readonly uint[] HamKeep = [0, 0xFFFF_FF00, 0xFF00_FFFF, 0xFFFF_00FF];
    private static readonly int[] ZeroOriginCols = new int[6];

    // Intra-scanline state used only while Copper is stepping through a visible line.
    private readonly uint[] _lineRenderPointers = new uint[6];
    private readonly int[] _linePlaneOriginCol = new int[6];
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
    internal int FetchStartSlot => _fetchStartReg;
    internal int FetchWordsLores => _fetchWordsLores;
    internal int LastLineBitplaneDmaSlots { get; private set; }
    internal int LastLineSpriteDmaSlots { get; private set; }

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
        if (offset >= 0x180 && offset <= 0x1BE && (offset & 1) == 0) { SetPalette((offset - 0x180) >> 1, (ushort)(value & 0x0FFF)); return; }
        switch (offset)
        {
            case 0x08E:
                _diwStrt = value;
                if (_inScanline && _lineDrawnDot == 0) _lineInWindow = EvaluateVerticalWindow(_lineBeam);
                return;
            case 0x090:
                _diwStop = value;
                if (_inScanline && _lineDrawnDot == 0) _lineInWindow = EvaluateVerticalWindow(_lineBeam);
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
                if (((_bplcon0 ^ value) & HiresBit) != 0 && CommitActivePlanesForTimingChange())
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
            case 0x108: _bpl1Mod = (short)(value & 0xFFFE); return;
            case 0x10A: _bpl2Mod = (short)(value & 0xFFFE); return;
            case 0x098: WriteClxcon(value); return;
        }
        if (offset is >= 0x120 and <= 0x17E && (offset & 1) == 0) { WriteSpriteRegister(offset, value); return; }
        if (offset is >= 0x0E0 and <= 0x0F6 && (offset & 1) == 0)
        {
            int plane = (offset - 0x0E0) >> 2;
            bool high = ((offset - 0x0E0) & 2) == 0;
            if (plane < 6)
            {
                if (high)
                {
                    _bitplanePointers[plane] = (_bitplanePointers[plane] & 0x0000FFFF) | ((uint)value << 16);
                }
                else
                {
                    _bitplanePointers[plane] = (_bitplanePointers[plane] & 0xFFFF0000) | (uint)(value & 0xFFFE);
                    if (_inScanline && !_linePointersAdvanced && _linePointersCaptured)
                    {
                        bool hires = (_bplcon0 & HiresBit) != 0;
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
        LastLineBitplaneDmaSlots = fetching ? planes * words : 0;
        if ((uint)row < AmigaProfile.PictureLines) DrawPictureRow(chipRam, row, hires, mode, planes, words, fetching, longField, inWindow);
        if (fetching) AdvancePointers(planes, words * 2);
    }

    internal void BeginScanline(ReadOnlySpan<byte> chipRam, int row, bool bitplaneDma, bool longField, bool spriteDma)
    {
        int beam = row + AmigaProfile.FirstVisibleLine;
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
        if (!_inScanline) return;
        int targetDot = Math.Clamp(copperHorizontal * 4 - 258, 0, Width);
        if (targetDot > _lineDrawnDot)
        {
            EnsureLinePointersCaptured();
            RenderSegment(chipRam, _lineDrawnDot, targetDot, bitplaneDma);
            _lineDrawnDot = targetDot;
        }
        int fetchEndH = Math.Min(_fetchStartReg + _fetchWordsLores * 8, 0xE1);
        if (!_linePointersAdvanced && copperHorizontal >= fetchEndH)
        {
            EnsureLinePointersCaptured();
            CommitLineBitplanePointers(bitplaneDma);
        }
    }

    // OCS Agnus DMA slot arbitration (HRM Chapter 6): Copper uses even colour-clock slots (2 per MOVE/SKIP).
    // Inside DDFSTRT..DDFSTOP, 5-plane LoRes claims 1/4 even slots, 6-plane LoRes or 3-plane HiRes claims 2/4,
    // and 4-plane HiRes claims all 4/4 even slots, delaying Copper instructions accordingly.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int AdvanceCopperHorizontal(int line, int horizontal, int evenSlotsNeeded, bool bitplaneDma)
    {
        if (!bitplaneDma || !_lineInWindow || line < PalVerticalBlankLines)
            return horizontal + (evenSlotsNeeded << 1);

        bool hires = (_bplcon0 & HiresBit) != 0;
        int planes = (_bplcon0 >> 12) & 7;
        if (planes > 6) planes = 6;
        if (hires && planes > 4) planes = 4;

        // Bitmask of which of the 4 even slots (0, 2, 4, 6) inside each 8-clock fetch block are claimed by bitplane DMA.
        int blockedMask = hires
            ? planes switch { 3 => 0b0101, 4 => 0b1111, _ => 0 }
            : planes switch { 5 => 0b0100, 6 => 0b1010, _ => 0 };
        if (blockedMask == 0)
            return horizontal + (evenSlotsNeeded << 1);

        int winStart = _fetchStartReg;
        int winEnd = Math.Min(winStart + _fetchWordsLores * 8, 0xE2);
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
            LastLineBitplaneDmaSlots = fetching ? planes * words : 0;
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
        int verticalStop = ((_diwStop >> 8) & 0xFF) | ((_diwStop & 0x8000) == 0 ? 0x100 : 0); // V8 is not V7
        // The OCS stop and vertical blank start take priority over a simultaneous start match.
        if (beam == 0 || beam == verticalStop) _verticalWindowOpen = false;
        else if (beam == verticalStart) _verticalWindowOpen = true;
        // A legacy save or a standalone render may begin without the earlier raster lines.
        return _verticalWindowOpen ??= beam >= verticalStart && (beam < verticalStop || verticalStop < verticalStart);
    }

    private bool CommitActivePlanesForTimingChange()
    {
        if (!_inScanline || _linePointersAdvanced || !_linePointersCaptured) return false;
        bool oldHires = (_bplcon0 & HiresBit) != 0;
        int oldOrigin = CurrentSegmentOriginCol(oldHires, FetchWords(oldHires) * 2, _lineDrawnDot);
        for (int plane = 0; plane < 6; plane++)
        {
            if (((_lineActivePlanesMask >> plane) & 1) == 0) continue;
            _bitplanePointers[plane] = unchecked(_bitplanePointers[plane] + (uint)(oldOrigin - _linePlaneOriginCol[plane]));
            _lineRenderPointers[plane] = _bitplanePointers[plane];
        }
        return true;
    }

    private void RefreshActivePlaneOrigins()
    {
        bool newHires = (_bplcon0 & HiresBit) != 0;
        int newOrigin = CurrentSegmentOriginCol(newHires, FetchWords(newHires) * 2, _lineDrawnDot);
        for (int plane = 0; plane < 6; plane++)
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
    private static void DecodeControl(ushort control, bool bitplaneDma, out bool hires, out Mode mode, out int planes)
    {
        hires = (control & HiresBit) != 0;
        planes = (control >> 12) & 7;
        if (planes > 6) planes = 6;
        if (hires && planes > 4) planes = 4;
        bool dual = (control & DblPlayfieldBit) != 0, homod = (control & HomodBit) != 0;
        mode = dual ? Mode.Dual
            : !hires && homod && planes >= 5 ? Mode.Ham
            : !hires && !homod && planes == 6 ? Mode.Ehb
            : Mode.Plain;
        if (!bitplaneDma) planes = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int CurrentSegmentOriginCol(bool hires, int bytes, int dot)
    {
        if (dot <= 0) return 0;
        int unit = hires ? 1 : 2;
        int fetchStart = (_fetchStartReg * 2 + (hires ? 9 : 17) - 0x81) * 2;
        int delta = dot - fetchStart;
        if (delta <= 0) return 0;
        int col = (delta / (8 * unit)) & ~1;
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
            _lineBitplaneSlots = Math.Max(_lineBitplaneSlots, planes * words);
        }
        _lineActivePlanesMask = 0;
    }

    public AmigaDeniseSnapshot Capture()
    {
        CompleteFrame();
        return new((ushort[])_colors.Clone(), (uint[])_bitplanePointers.Clone(), (uint[])_frame.Clone(), _bplcon0, _bpl1Mod, _bpl2Mod,
            _diwStrt, _diwStop, _ddfStrt, _ddfStop, _bplcon1, _bplcon2, CaptureSprites(), _verticalWindowOpen);
    }

    public void Restore(AmigaDeniseSnapshot s)
    {
        // A frame of picture lines only is the 640x256 frame from before interlace: each line is copied to both of its rows.
        bool wholeFrame = s.Frame.Length == _frame.Length;
        bool pictureOnly = s.Frame.Length == Width * AmigaProfile.PictureLines;
        if (s.Colors.Length != _colors.Length || s.BitplanePointers.Length != _bitplanePointers.Length || (!wholeFrame && !pictureOnly))
            throw new ArgumentException("Invalid Denise snapshot.", nameof(s));
        for (int i = 0; i < _colors.Length; i++) SetPalette(i, s.Colors[i]);
        s.BitplanePointers.CopyTo(_bitplanePointers, 0);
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
        // A save state from before the fetch registers existed was a HiRes picture only with the HiRes fetch window, $3C/$D4.
        if (pictureOnly && (s.Bplcon0 & HiresBit) != 0) { _ddfStrt = 0x3C; _ddfStop = 0xD4; }
        UpdateFetchWords();
    }

    public void Reset()
    {
        Array.Clear(_colors); Array.Fill(_argb, 0xFF00_0000); Array.Clear(_bitplanePointers); Array.Clear(_frame); Array.Clear(_singleRow);
        _bplcon0 = _bplcon1 = _bplcon2 = 0; _bpl1Mod = _bpl2Mod = 0;
        _diwStrt = DefaultDiwStrt; _diwStop = DefaultDiwStop; _ddfStrt = DefaultDdfStrt; _ddfStop = DefaultDdfStop;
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
        else output.Fill(_argb[0]);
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
            for (int plane = 0; plane < 6; plane++)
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
            if (fetching) _lineBitplaneSlots = Math.Max(_lineBitplaneSlots, planes * words);
        }

        if ((uint)_lineRow >= AmigaProfile.PictureLines) return;

        Span<uint> output = _frame.AsSpan(_lineOutputStart, Width);
        if (fetching)
        {
            if (startDot == 0) _lineHamHeld = _argb[0];
            DrawLineSegment(chipRam, output, hires, mode, planes, words, startDot, endDot, _lineRenderPointers, _linePlaneOriginCol, ref _lineHamHeld);
            if (mode != Mode.Ham) _lineHamHeld = output[endDot - 1];
        }
        else
        {
            output[startDot..endDot].Fill(_argb[0]);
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
        // Frame dot of the first fetched pixel. The beam position $81 is frame dot 0 and H counts two dots per position.
        int fetchStart = (_fetchStartReg * 2 + (hires ? 9 : 17) - 0x81) * 2;

        DrawPlanes(chipRam, output, hires, mode, planes, bytes, fetchStart, unit, startDot, endDot, pointers, originCols, ref hamHeld);
        DisplayWindowDots(out int left, out int right);
        if (startDot < left)
        {
            int clipEnd = Math.Min(endDot, left);
            output[startDot..clipEnd].Fill(_argb[0]);
        }
        if (endDot > right)
        {
            int clipStart = Math.Max(startDot, right);
            output[clipStart..endDot].Fill(_argb[0]);
        }
    }

    // Scroll (BPLCON1: planes 1, 3, 5 by the low nibble, planes 2, 4, 6 by the high one), any display window, dual playfield, HAM and EHB.
    // perf-reviewed 2026-12-27: unified single-pass and mid-scanline segmented DrawPlanes with 0 B heap allocations;
    // Release best-of-5 / 3 frames: LoRes 5p 0.709 -> 0.674 ms, HAM 6p 0.873 -> 0.784 ms, EHB 6p 0.752 -> 0.690 ms, Dual 4p 0.697 -> 0.636 ms, 0 B.
    private void DrawPlanes(ReadOnlySpan<byte> chipRam, Span<uint> output, bool hires, Mode mode, int planes, int bytes, int fetchStart, int unit,
        int startDot, int endDot, uint[] pointers, int[] originCols, ref uint hamHeld)
    {
        int mask = chipRam.Length - 1, width = Width / unit;
        int startPixel = startDot / unit;
        int endPixel = (endDot + unit - 1) / unit;
        Span<byte> buffer = _pixels;
        if (startDot == 0 && endDot == Width) buffer.Clear();
        else buffer.Slice(8 + startPixel, endPixel - startPixel).Clear();
        // A scroll unit is 2 HiRes dots in both resolutions (Hardware Reference Manual: BPLCON1 scrolls in steps of 2 HiRes pixels).
        // In HiRes only the low three bits of each nibble act (8-15 repeat 0-7); LoRes uses all four.
        int scrollMask = hires ? 0x7 : 0xF;
        for (int group = 0; group < 2; group++) // planes 1, 3, 5, then planes 2, 4, 6: each group has its own delay
        {
            // The first fetched pixel. fetchStart is a multiple of 16 dots and the delay is even, so the division is exact.
            int start = (fetchStart + ((_bplcon1 >> (group * 4)) & scrollMask) * 2) / unit;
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

        ReadOnlySpan<byte> pixels = buffer.Slice(8 + startPixel, endPixel - startPixel);
        Span<ulong> pairs = MemoryMarshal.Cast<uint, ulong>(output); // a LoRes pixel is two equal frame dots
        bool alignedLores = ((startDot | endDot) & 1) == 0;
        Span<uint> table = stackalloc uint[64];
        scoped ReadOnlySpan<uint> colors = _argb; // plain and EHB: indexes 32-63 are the half-brightness copies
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
            if (startDot == 0 && fetchStart < 0)
            {
                int firstGroupStart = fetchStart / unit + (_bplcon1 & scrollMask);
                int secondGroupStart = fetchStart / unit + ((_bplcon1 >> 4) & scrollMask);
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
            byte[] indices = (_bplcon2 & Pf2PriorityBit) != 0 ? DualPf2Front : DualPf1Front;
            for (int value = 0; value < 64; value++) table[value] = _argb[indices[value]];
            colors = table;
        }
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

    // The fetch works in whole 8-colour-clock units: DDFSTRT/DDFSTOP bits 1-0 are ignored, the start is kept in $18-$D8 and the stop
    // at most $D8 (a stop before the start means $D8). LoRes words = (stop - start + 7) / 8 + 1; HiRes is twice that. Worked out when
    // the registers change rather than on every line.
    private void UpdateFetchWords()
    {
        int start = Math.Clamp(_ddfStrt & 0xFC, 0x18, 0xD8);
        int stop = Math.Min(_ddfStop & 0xFC, 0xD8);
        if (stop < start) stop = 0xD8;
        _fetchStartReg = start;
        _fetchWordsLores = (stop - start + 7) / 8 + 1;
        _fetchWordsHires = 2 * _fetchWordsLores;
    }

    private int FetchWords(bool hires) => hires ? _fetchWordsHires : _fetchWordsLores;

    private void AdvancePointers(int planes, int bytes)
    {
        for (int plane = 0; plane < planes; plane++)
            _bitplanePointers[plane] = unchecked(_bitplanePointers[plane] + (uint)(bytes + ((plane & 1) == 0 ? _bpl1Mod : _bpl2Mod)));
    }

    private void SetPalette(int index, ushort color)
    {
        _colors[index] = color;
        _argb[index] = ToArgb(color);
        _argb[index + 32] = ToArgbHalf(color);
    }

    private static uint[] Black()
    {
        uint[] palette = new uint[64];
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
