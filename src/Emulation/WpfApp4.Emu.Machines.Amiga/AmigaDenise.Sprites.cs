namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Sprite and collision state of <see cref="AmigaDenise"/>. The arrays hold the eight sprites: the SPRxPT registers, the DMA list
/// pointer and state, the POS/CTL words and the DATA/DATB words. Armed flags say which sprites are drawn. All of it is optional in
/// the snapshot: a save state without it loads with the sprites off and CLXCON/CLXDAT cleared.
/// </summary>
public sealed record AmigaSpriteSnapshot(uint[] Pointers, ushort[] Pos, ushort[] Ctl, ushort[] DataA, ushort[] DataB,
    bool[] Armed, byte[] State, ushort Clxcon, ushort Clxdat);

// Sprites and collisions (Amiga Hardware Reference Manual, sprite and collision chapters). A sprite is LoRes: each pixel is two frame
// dots and the sprite is 16 pixels wide. Sprites are composed on the index of each line (the playfield bits per pixel), not per dot
// of the playfields; the palette and the playfield output are untouched when no sprite is armed and no collision bit is pending.
public sealed partial class AmigaDenise
{
    private const int SpriteCount = 8, LoresWidth = AmigaProfile.Width / 2;
    private const int SpriteListStartLine = 25; // the end of the vertical blank: the sprite list starts (DMA fetches from here on)
    private const int SpriteStateIdle = 0, SpriteStateFetch = 1, SpriteStateWait = 2, SpriteStateActive = 3;
    // The sprite horizontal position counts from $80: a sprite at HSTART $80 is LoRes pixel 0 of the frame line.
    private const int SpriteHStartOffset = 0x80;
    // Bit 9-14 of CLXDAT: the sprite pairs (0,1) (0,2) (0,3) (1,2) (1,3) (2,3).
    private static readonly ushort[] SpriteSpriteBits = BuildSpriteSpriteBits();

    private readonly uint[] _spritePointers = new uint[SpriteCount];     // SPRxPT: written by the CPU, advanced by the sprite DMA
    private readonly ushort[] _spritePos = new ushort[SpriteCount], _spriteCtl = new ushort[SpriteCount];
    private readonly ushort[] _spriteDataA = new ushort[SpriteCount], _spriteDataB = new ushort[SpriteCount];
    private readonly byte[] _spriteState = new byte[SpriteCount];
    private byte _armedMask, _listMask; // bit s: sprite s is armed; sprite s is in the DMA list (not idle)
    private byte _drawnMask;            // bit s: sprite s has been armed since the reset (the host hides its cursor for sprite 0)
    // POS/CTL of sprite 0 (the Workbench pointer) as last positioned. The DMA list ends each frame with POS=CTL=0, so the live words are
    // zero most of the frame; the host mouse needs the pointer position to home the guest pointer under the host one.
    private ushort _pointerPos, _pointerCtl;
    private ushort _clxcon, _clxdat;
    // Bit v is set when the playfield value v (the plane bits of a pixel) matches the odd (even) planes; all set with no plane enabled.
    private ulong _oddHit = ulong.MaxValue, _evenHit = ulong.MaxValue;
    // Per LoRes pixel of the line: colour index 16-31 (0 transparent), the pair in front, and the pairs that count for the collisions.
    private readonly byte[] _spriteColour = new byte[LoresWidth + 16], _spritePair = new byte[LoresWidth + 16], _spritePresence = new byte[LoresWidth + 16];
    private int _spanLo, _spanHi; // the LoRes pixels this line's sprites touch
    private bool _spritesDirty = true;

    /// <summary>True once the sprite has been armed since the last reset (or restored armed). Sticky: a DMA-driven pointer is armed on its own lines only.</summary>
    public bool SpriteDrawn(int sprite) => ((_drawnMask >> sprite) & 1) != 0;

    /// <summary>
    /// Frame dot of the top-left corner of sprite 0 (the Workbench pointer) from its last non-empty POS/CTL words; false until it has
    /// been positioned. A LoRes pixel is two dots and a picture line two frame rows. The pointer's hotspot offset is not applied.
    /// </summary>
    public bool TryGetPointerPosition(out int frameX, out int frameY)
    {
        frameX = frameY = 0;
        if (_pointerPos == 0 && _pointerCtl == 0) return false;
        frameX = (HStartOf(_pointerPos, _pointerCtl) - SpriteHStartOffset) * 2;
        frameY = (VStartOf(_pointerPos, _pointerCtl) - AmigaProfile.FirstVisibleLine) * 2;
        return true;
    }

    /// <summary>CLXDAT: reading clears it; bit 15 always reads 1.</summary>
    public ushort ReadClxdat()
    {
        ushort value = (ushort)(_clxdat | 0x8000);
        _clxdat = 0;
        return value;
    }

    /// <summary>Sprite registers $120-$17E. A CTL write disarms the sprite and a DATA write arms it.</summary>
    private void WriteSpriteRegister(ushort offset, ushort value)
    {
        _spritesDirty = true;
        if (offset < 0x140)
        {
            int sprite = (offset - 0x120) >> 2;
            _spritePointers[sprite] = ((offset - 0x120) & 2) == 0
                ? (_spritePointers[sprite] & 0x0000FFFF) | ((uint)value << 16)
                : (_spritePointers[sprite] & 0xFFFF0000) | value;
            return;
        }
        int index = (offset - 0x140) >> 3;
        switch ((offset - 0x140) & 7)
        {
            case 0: _spritePos[index] = value; if (index == 0 && value != 0) _pointerPos = value; break;
            case 2: _spriteCtl[index] = value; if (index == 0 && value != 0) _pointerCtl = value; SetArmed(index, false); break;
            case 4: _spriteDataA[index] = value; SetArmed(index, true); break;
            case 6: _spriteDataB[index] = value; break;
        }
    }

    /// <summary>CLXCON: the plane enables and match values decide which playfield values count for the collisions.</summary>
    private void WriteClxcon(ushort value)
    {
        _clxcon = value;
        UpdateCollisionMasks();
        _spritesDirty = true;
    }

    // Planes 1-6 are pixel bits 0-5 of the index: CLXCON bits 11-6 enable them, bits 5-0 hold the match values. Odd planes are bits 0, 2, 4.
    private void UpdateCollisionMasks()
    {
        int enable = (_clxcon >> 6) & 0x3F, match = _clxcon & 0x3F;
        ulong odd = 0, even = 0;
        for (int value = 0; value < 64; value++)
        {
            if (((value ^ match) & enable & 0x15) == 0) odd |= 1UL << value;
            if (((value ^ match) & enable & 0x2A) == 0) even |= 1UL << value;
        }
        _oddHit = odd;
        _evenHit = even;
    }

    /// <summary>Starts the sprite DMA list at the end of the vertical blank. Called on every line; does nothing but the check otherwise.</summary>
    private void SpriteListLine(ReadOnlySpan<byte> chipRam, int beam, bool spriteDma)
    {
        if (beam == SpriteListStartLine)
        {
            for (int sprite = 0; sprite < SpriteCount; sprite++) SetSpriteState(sprite, SpriteStateFetch);
            _spritesDirty = true;
        }
        // No DMA before the list starts: lines 0-24 fetch nothing, whatever state a sprite was left in.
        if (beam < SpriteListStartLine || !spriteDma || _listMask == 0) return;
        // perf-reviewed 2026-12-08: only sprites in the list are visited; the common line (no list) costs one mask test.
        int spriteSlots = 0;
        for (int sprite = 0; sprite < SpriteCount; sprite++)
        {
            if ((_listMask & (1 << sprite)) == 0) continue;
            if (_spriteState[sprite] == SpriteStateFetch) { FetchControlWords(chipRam, sprite); spriteSlots += 2; _spritesDirty = true; }
            if (_spriteState[sprite] == SpriteStateWait && beam == VStart(sprite)) { SetSpriteState(sprite, SpriteStateActive); _spritesDirty = true; }
            if (_spriteState[sprite] != SpriteStateActive) continue;
            if (beam == VStop(sprite)) { FetchControlWords(chipRam, sprite); spriteSlots += 2; _spritesDirty = true; }
            else { FetchData(chipRam, sprite); spriteSlots += 2; _spritesDirty = true; }
        }
        LastLineSpriteDmaSlots = spriteSlots;
    }

    // POS and CTL at the DMA pointer. A CTL fetch disarms the sprite; POS=CTL=0 ends the list for the frame.
    private void FetchControlWords(ReadOnlySpan<byte> chipRam, int sprite)
    {
        uint address = _spritePointers[sprite];
        ushort pos = ReadChipWord(chipRam, address), ctl = ReadChipWord(chipRam, address + 2);
        _spritePointers[sprite] = address + 4;
        _spritePos[sprite] = pos;
        _spriteCtl[sprite] = ctl;
        if (sprite == 0 && (pos != 0 || ctl != 0)) { _pointerPos = pos; _pointerCtl = ctl; }
        SetArmed(sprite, false);
        SetSpriteState(sprite, pos == 0 && ctl == 0 ? SpriteStateIdle : SpriteStateWait);
    }

    // DATA and DATB of one line of a sprite inside its vertical range. The DATA fetch arms it.
    private void FetchData(ReadOnlySpan<byte> chipRam, int sprite)
    {
        uint address = _spritePointers[sprite];
        _spriteDataA[sprite] = ReadChipWord(chipRam, address);
        _spriteDataB[sprite] = ReadChipWord(chipRam, address + 2);
        _spritePointers[sprite] = address + 4;
        SetArmed(sprite, true);
    }

    private static ushort ReadChipWord(ReadOnlySpan<byte> chipRam, uint address)
    {
        uint mask = (uint)chipRam.Length - 1, at = address & mask & ~1u;
        return (ushort)((chipRam[(int)at] << 8) | chipRam[(int)((at + 1) & mask)]);
    }

    private void SetSpriteState(int sprite, int state)
    {
        _spriteState[sprite] = (byte)state;
        if (state == SpriteStateIdle) _listMask &= (byte)~(1 << sprite);
        else _listMask |= (byte)(1 << sprite);
    }

    private void SetArmed(int sprite, bool armed)
    {
        if (armed) _armedMask |= (byte)(1 << sprite);
        else _armedMask &= (byte)~(1 << sprite);
    }

    private static int HStartOf(ushort pos, ushort ctl) => ((pos & 0xFF) << 1) | (ctl & 1);
    private static int VStartOf(ushort pos, ushort ctl) => (pos >> 8) | ((ctl & 4) << 6);
    private int HStart(int sprite) => HStartOf(_spritePos[sprite], _spriteCtl[sprite]);
    private int VStart(int sprite) => VStartOf(_spritePos[sprite], _spriteCtl[sprite]);
    private int VStop(int sprite) => (_spriteCtl[sprite] >> 8) | ((_spriteCtl[sprite] & 2) << 7);

    // Sprite pixel value of DATA/DATB bit (15 - k): DATB * 2 + DATA.
    private static int PixelValue(ushort dataA, ushort dataB, int k) => (((dataB >> (15 - k)) & 1) << 1) | ((dataA >> (15 - k)) & 1);

    // The value of an armed sprite at LoRes pixel x of the line; 0 outside its 16 pixels.
    private int SpriteValue(int sprite, int x)
    {
        int k = x - (HStart(sprite) - SpriteHStartOffset);
        return (uint)k < 16 && ((_armedMask >> sprite) & 1) != 0 ? PixelValue(_spriteDataA[sprite], _spriteDataB[sprite], k) : 0;
    }

    private bool IncludeOdd(int pair) => ((_clxcon >> (12 + pair)) & 1) != 0;

    // perf-reviewed 2026-12-08: no allocation. Composed from the lowest priority up, so a lower sprite number overwrites a higher one.
    // Work is per sprite pixel (16 per armed sprite) and only on lines with an armed sprite; eight armed sprites measured 3.9 ms per
    // 3 frames (about 4 us a line, AmigaPerformanceTests, Release).
    // perf-todo: the compose loops per pixel; a word-wise compose of each sprite row is the upgrade path if eight sprites matter.
    private void ComposeSprites()
    {
        _drawnMask |= _armedMask;
        Array.Clear(_spriteColour); Array.Clear(_spritePresence);
        _spanLo = int.MaxValue; _spanHi = 0;
        for (int pair = 3; pair >= 0; pair--)
        {
            if (((_spriteCtl[2 * pair + 1] >> 7) & 1) != 0) { ComposeAttached(pair); continue; } // ATT on the odd sprite
            if (((_armedMask >> (2 * pair + 1)) & 1) != 0) ComposeSingle(2 * pair + 1, pair, IncludeOdd(pair));
            if (((_armedMask >> (2 * pair)) & 1) != 0) ComposeSingle(2 * pair, pair, true);
        }
        _spritesDirty = false;
    }

    // Colours 16 + pair * 4 + value; a pixel of value 0 is transparent.
    private void ComposeSingle(int sprite, int pair, bool counted)
    {
        int x0 = HStart(sprite) - SpriteHStartOffset;
        int lo = Math.Max(x0, 0), hi = Math.Min(x0 + 16, LoresWidth);
        if (lo >= hi) return;
        byte bit = (byte)(1 << pair);
        ushort dataA = _spriteDataA[sprite], dataB = _spriteDataB[sprite];
        for (int x = lo; x < hi; x++)
        {
            int value = PixelValue(dataA, dataB, x - x0);
            if (value == 0) continue;
            _spriteColour[x] = (byte)(16 + 4 * pair + value);
            _spritePair[x] = (byte)pair;
            if (counted) _spritePresence[x] |= bit;
        }
        ExtendSpan(lo, hi);
    }

    // One 4-bit value per pixel: the odd sprite's 2 bits above the even sprite's. Colours 16-31.
    private void ComposeAttached(int pair)
    {
        int even = 2 * pair, odd = even + 1;
        if (((_armedMask >> even) & 1) == 0 && ((_armedMask >> odd) & 1) == 0) return;
        int lo = Math.Max(Math.Min(HStart(even), HStart(odd)) - SpriteHStartOffset, 0);
        int hi = Math.Min(Math.Max(HStart(even), HStart(odd)) - SpriteHStartOffset + 16, LoresWidth);
        byte bit = (byte)(1 << pair);
        bool counted = IncludeOdd(pair);
        for (int x = lo; x < hi; x++)
        {
            int evenValue = SpriteValue(even, x), oddValue = SpriteValue(odd, x);
            if (evenValue != 0) _spritePresence[x] |= bit;
            if (oddValue != 0 && counted) _spritePresence[x] |= bit;
            int value = evenValue | (oddValue << 2);
            if (value == 0) continue;
            _spriteColour[x] = (byte)(16 + value);
            _spritePair[x] = (byte)pair;
        }
        ExtendSpan(lo, hi);
    }

    private void ExtendSpan(int lo, int hi)
    {
        if (lo >= hi) return;
        _spanLo = Math.Min(_spanLo, lo);
        _spanHi = Math.Max(_spanHi, hi);
    }

    // The playfield value of a pixel: from the line's index buffer when a playfield is fetched, otherwise background (0).
    private int PfValue(int index, bool fetching) => fetching ? _pixels[8 + index] : 0;

    // The collisions: sprite pairs against the odd and even planes, and sprite pairs against each other. HiRes checks both dots under each sprite pixel.
    // perf-reviewed 2026-12-09: HiRes samples both dots; window clipping keeps the full-window LoRes fast path. Eight sprites / 3 frames: 3.934 -> 4.130 ms (CLXCON 0), 4.759 -> 4.785 ms (all planes), 0 B.
    private void CollideSprites(bool hires, bool fetching, int left, int right)
    {
        ushort bits = _clxdat;
        bool clipped = left != 0 || right != Width;
        int from = clipped ? Math.Max(_spanLo, left >> 1) : _spanLo;
        int to = clipped ? Math.Min(_spanHi, (right + 1) >> 1) : _spanHi;
        for (int x = from; x < to; x++)
        {
            int members = _spritePresence[x];
            if (members == 0) continue;
            bits |= SpriteSpriteBits[members];
            if (hires)
            {
                int firstDot = 2 * x, pastDot = firstDot + 2;
                if (clipped)
                {
                    if (firstDot < left) firstDot = left;
                    if (pastDot > right) pastDot = right;
                }
                for (int dot = firstDot; dot < pastDot; dot++)
                {
                    int value = PfValue(dot, fetching);
                    if (((_oddHit >> value) & 1) != 0) bits |= (ushort)(members << 1);
                    if (((_evenHit >> value) & 1) != 0) bits |= (ushort)(members << 5);
                }
            }
            else
            {
                int value = PfValue(x, fetching);
                if (((_oddHit >> value) & 1) != 0) bits |= (ushort)(members << 1);
                if (((_evenHit >> value) & 1) != 0) bits |= (ushort)(members << 5);
            }
        }
        _clxdat = bits;
    }

    // CLXDAT bit 0: the odd and even planes match at one pixel. Sticky until CLXDAT is read, so the scan stops at the first hit.
    // perf-reviewed 2026-12-09: no plane enabled makes every value match; collision search is clipped to DIW and keeps a full-window span fast path.
    private void PlayfieldCollision(bool fetching, int width, bool hires, int left, int right)
    {
        if (left >= right) return;
        ulong both = _oddHit & _evenHit;
        if (!fetching) { if ((both & 1) != 0) _clxdat |= 1; return; }
        ReadOnlySpan<byte> pixels;
        if (left == 0 && right == Width) pixels = _pixels.AsSpan(8, width);
        else
        {
            int unit = hires ? 1 : 2;
            int from = Math.Clamp(left / unit, 0, width), to = Math.Clamp((right + unit - 1) / unit, from, width);
            if (from >= to) return;
            pixels = _pixels.AsSpan(8 + from, to - from);
        }
        for (int i = 0; i < pixels.Length; i++)
            if (((both >> pixels[i]) & 1) != 0) { _clxdat |= 1; return; }
    }

    // perf-reviewed 2026-12-08: called only for a picture line with an armed sprite or a pending CLXDAT bit 0 (see DrawPictureRow).
    private void SpritesAndCollisions(Span<uint> output, bool hires, Mode mode, bool fetching, int left, int right)
    {
        if (_armedMask != 0)
        {
            if (_spritesDirty) ComposeSprites();
            CollideSprites(hires, fetching, left, right);
            OverlaySprites(output, hires, mode, fetching, left, right);
        }
        if ((_clxdat & 1) == 0 && (_oddHit & _evenHit) != 0) PlayfieldCollision(fetching, hires ? Width : Width / 2, hires, left, right);
    }

    // Sprites are drawn in front of or behind the playfield by the PF1P/PF2P priorities: pairs below the value are in front.
    // The background counts as value 8 (in front of everything). Clipped to the display window and segment, both dots of each LoRes pixel.
    // perf-reviewed 2026-12-08: visits only the LoRes pixels a sprite touched on this line, within the display window.
    private void OverlaySprites(Span<uint> output, bool hires, Mode mode, bool fetching, int left, int right)
    {
        int from = Math.Max(_spanLo, left >> 1), to = Math.Min(_spanHi, (right + 1) >> 1);
        for (int x = from; x < to; x++)
        {
            byte colour = _spriteColour[x];
            if (colour == 0) continue;
            int pair = _spritePair[x];
            int dotStart = Math.Max(2 * x, left);
            int dotEnd = Math.Min(2 * x + 2, right);
            for (int dot = dotStart; dot < dotEnd; dot++)
            {
                int limit = fetching ? FrontLimit(PfValue(hires ? dot : x, true), mode) : 8;
                if (pair < limit) output[dot] = _argb[colour];
            }
        }
    }

    // The number of sprite pairs in front of the playfield at this value (PF1P, PF2P, or 8 for the background).
    private int FrontLimit(int value, Mode mode)
    {
        int pf1 = _bplcon2 & 7, pf2 = (_bplcon2 >> 3) & 7;
        if (mode == Mode.Dual)
        {
            int index = (_bplcon2 & Pf2PriorityBit) != 0 ? DualPf2Front[value] : DualPf1Front[value];
            return index == 0 ? 8 : index >= 8 ? pf2 : pf1;
        }
        return value != 0 ? pf2 : 8; // single playfield: PF2P applies
    }

    private void DisplayWindowDots(out int left, out int right)
    {
        int diwStart = ((_diwStrt & 0xFF) - 0x81) * 2, diwStop = ((_diwStop & 0xFF) + 0x100 - 0x81) * 2;
        left = Math.Clamp(diwStart, 0, Width);
        right = Math.Clamp(diwStop, left, Width);
    }

    private static ushort[] BuildSpriteSpriteBits()
    {
        ushort[] table = new ushort[16];
        int bit = 9;
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++, bit++)
                for (int members = 0; members < 16; members++)
                    if (((members >> a) & 1) != 0 && ((members >> b) & 1) != 0) table[members] |= (ushort)(1 << bit);
        return table;
    }

    private void ResetSprites()
    {
        Array.Clear(_spritePointers); Array.Clear(_spritePos); Array.Clear(_spriteCtl);
        Array.Clear(_spriteDataA); Array.Clear(_spriteDataB); Array.Clear(_spriteState);
        _armedMask = _listMask = _drawnMask = 0;
        _pointerPos = _pointerCtl = 0;
        _clxcon = _clxdat = 0;
        _spritesDirty = true;
        UpdateCollisionMasks();
    }

    private AmigaSpriteSnapshot CaptureSprites()
    {
        bool[] armed = new bool[SpriteCount];
        for (int sprite = 0; sprite < SpriteCount; sprite++) armed[sprite] = ((_armedMask >> sprite) & 1) != 0;
        return new((uint[])_spritePointers.Clone(), (ushort[])_spritePos.Clone(), (ushort[])_spriteCtl.Clone(),
            (ushort[])_spriteDataA.Clone(), (ushort[])_spriteDataB.Clone(), armed, (byte[])_spriteState.Clone(), _clxcon, _clxdat);
    }

    private void RestoreSprites(AmigaSpriteSnapshot s)
    {
        if (s.Pointers.Length != SpriteCount || s.Pos.Length != SpriteCount || s.Ctl.Length != SpriteCount
            || s.DataA.Length != SpriteCount || s.DataB.Length != SpriteCount || s.Armed.Length != SpriteCount || s.State.Length != SpriteCount)
            throw new ArgumentException("Invalid Amiga sprite snapshot.");
        s.Pointers.CopyTo(_spritePointers, 0);
        s.Pos.CopyTo(_spritePos, 0); s.Ctl.CopyTo(_spriteCtl, 0); s.DataA.CopyTo(_spriteDataA, 0); s.DataB.CopyTo(_spriteDataB, 0);
        _armedMask = _listMask = 0;
        for (int sprite = 0; sprite < SpriteCount; sprite++)
        {
            SetArmed(sprite, s.Armed[sprite]);
            SetSpriteState(sprite, s.State[sprite] & 3);
        }
        _drawnMask |= _armedMask;
        _clxcon = s.Clxcon; _clxdat = s.Clxdat;
        _spritesDirty = true;
        UpdateCollisionMasks();
    }
}
