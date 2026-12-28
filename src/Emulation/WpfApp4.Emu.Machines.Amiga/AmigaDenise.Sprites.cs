namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Sprite and collision state of <see cref="AmigaDenise"/>. The arrays hold the eight sprites: the SPRxPT registers, the DMA list
/// pointer and state, the POS/CTL words and the DATA/DATB words. Armed flags say which sprites are drawn. All of it is optional in
/// the snapshot: a save state without it loads with the sprites off and CLXCON/CLXDAT cleared.
/// </summary>
public sealed record AmigaSpriteSnapshot(uint[] Pointers, ushort[] Pos, ushort[] Ctl, ushort[] DataA, ushort[] DataB,
    bool[] Armed, byte[] State, ushort Clxcon, ushort Clxdat,
    ulong[]? DataA64 = null, ulong[]? DataB64 = null);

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
    private readonly ulong[] _spriteDataA = new ulong[SpriteCount], _spriteDataB = new ulong[SpriteCount];
    private readonly byte[] _spriteState = new byte[SpriteCount];
    private byte _armedMask, _listMask; // bit s: sprite s is armed; sprite s is in the DMA list (not idle)
    private byte _drawnMask;            // bit s: sprite s has been armed since the reset (the host hides its cursor for sprite 0)
    // POS/CTL of sprite 0 (the Workbench pointer) as last positioned. The DMA list ends each frame with POS=CTL=0, so the live words are
    // zero most of the frame; the host mouse needs the pointer position to home the guest pointer under the host one.
    private ushort _pointerPos, _pointerCtl;
    private ushort _clxcon, _clxcon2, _clxdat;
    // Bit v is set when the playfield value v (the plane bits of a pixel) matches the odd (even) planes; all set with no plane enabled.
    private ulong _oddHit = ulong.MaxValue, _evenHit = ulong.MaxValue;
    private readonly ulong[] _oddHit256 = [ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, ulong.MaxValue];
    private readonly ulong[] _evenHit256 = [ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, ulong.MaxValue];
    // Per sprite pixel of the line (LoRes 0..319, or HiRes 0..639 when BPLCON3.SPRES==2): colour index (0 transparent), pair in front, and pairs for collisions.
    private readonly byte[] _spriteColour = new byte[Width + 16], _spritePair = new byte[Width + 16], _spritePresence = new byte[Width + 16];
    private int _spanLo, _spanHi; // the sprite pixels this line's sprites touch
    private bool _spritesDirty = true;
    private bool _composedHires;

    private int SpriteWidth => IsAga ? (((_fmode >> 2) & 3) switch { 0 => 16, 3 => 64, _ => 32 }) : 16;
    private bool HiresSprites => IsAga && ((_bplcon3 >> 6) & 3) == 2;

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
            case 4: _spriteDataA[index] = (ulong)value << 48; SetArmed(index, true); break;
            case 6: _spriteDataB[index] = (ulong)value << 48; break;
        }
    }

    /// <summary>CLXCON: the plane enables and match values decide which playfield values count for the collisions.</summary>
    private void WriteClxcon(ushort value)
    {
        _clxcon = value;
        UpdateCollisionMasks();
        _spritesDirty = true;
    }

    /// <summary>CLXCON2 (AGA): plane 7 and 8 enables (bits 7..6) and match values (bits 1..0).</summary>
    private void WriteClxcon2(ushort value)
    {
        _clxcon2 = value;
        UpdateCollisionMasks();
        _spritesDirty = true;
    }

    // Planes 1-8 are pixel bits 0-7 of the index: CLXCON bits 11-6 enable planes 1-6, bits 5-0 hold their match values;
    // CLXCON2 bits 7-6 enable planes 8-7, bits 1-0 hold their match values. Odd planes are bits 0, 2, 4, 6.
    private void UpdateCollisionMasks()
    {
        int enable = ((_clxcon >> 6) & 0x3F) | (IsAga ? (_clxcon2 & 0xC0) : 0);
        int match = (_clxcon & 0x3F) | (IsAga ? ((_clxcon2 & 0x03) << 6) : 0);
        for (int bank = 0; bank < 4; bank++)
        {
            ulong odd = 0, even = 0;
            int baseVal = bank << 6;
            for (int i = 0; i < 64; i++)
            {
                int value = baseVal | i;
                if (((value ^ match) & enable & 0x55) == 0) odd |= 1UL << i;
                if (((value ^ match) & enable & 0xAA) == 0) even |= 1UL << i;
            }
            _oddHit256[bank] = odd;
            _evenHit256[bank] = even;
        }
        _oddHit = _oddHit256[0];
        _evenHit = _evenHit256[0];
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
        int width = SpriteWidth;
        int stride = width == 16 ? 4 : width == 32 ? 8 : 16;
        ushort pos = ReadChipWord(chipRam, address), ctl = ReadChipWord(chipRam, address + (uint)(stride >> 1));
        _spritePointers[sprite] = address + (uint)stride;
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
        int width = SpriteWidth;
        if (width == 16)
        {
            _spriteDataA[sprite] = (ulong)ReadChipWord(chipRam, address) << 48;
            _spriteDataB[sprite] = (ulong)ReadChipWord(chipRam, address + 2) << 48;
            _spritePointers[sprite] = address + 4;
        }
        else if (width == 32)
        {
            _spriteDataA[sprite] = (ulong)ReadChipLong(chipRam, address) << 32;
            _spriteDataB[sprite] = (ulong)ReadChipLong(chipRam, address + 4) << 32;
            _spritePointers[sprite] = address + 8;
        }
        else
        {
            _spriteDataA[sprite] = ReadChipQuad(chipRam, address);
            _spriteDataB[sprite] = ReadChipQuad(chipRam, address + 8);
            _spritePointers[sprite] = address + 16;
        }
        SetArmed(sprite, true);
    }

    private static ushort ReadChipWord(ReadOnlySpan<byte> chipRam, uint address)
    {
        uint mask = (uint)chipRam.Length - 1, at = address & mask & ~1u;
        return (ushort)((chipRam[(int)at] << 8) | chipRam[(int)((at + 1) & mask)]);
    }

    private static uint ReadChipLong(ReadOnlySpan<byte> chipRam, uint address) =>
        ((uint)ReadChipWord(chipRam, address) << 16) | ReadChipWord(chipRam, address + 2);

    private static ulong ReadChipQuad(ReadOnlySpan<byte> chipRam, uint address) =>
        ((ulong)ReadChipLong(chipRam, address) << 32) | ReadChipLong(chipRam, address + 4);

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

    // Sprite pixel value of DATA/DATB bit (63 - k): DATB * 2 + DATA.
    private static int PixelValue(ulong dataA, ulong dataB, int k)
    {
        int shift = 63 - k;
        return (int)((((dataB >> shift) & 1) << 1) | ((dataA >> shift) & 1));
    }

    // The value of an armed sprite at sprite coordinate x of the line; 0 outside its width.
    private int SpriteValue(int sprite, int x, int width, bool hiresSprites)
    {
        int x0 = HStart(sprite) - SpriteHStartOffset;
        if (hiresSprites) x0 <<= 1;
        int k = x - x0;
        return (uint)k < (uint)width && ((_armedMask >> sprite) & 1) != 0 ? PixelValue(_spriteDataA[sprite], _spriteDataB[sprite], k) : 0;
    }

    private bool IncludeOdd(int pair) => ((_clxcon >> (12 + pair)) & 1) != 0;

    // perf-reviewed 2026-12-08: no allocation. Composed from the lowest priority up, so a lower sprite number overwrites a higher one.
    private void ComposeSprites()
    {
        _drawnMask |= _armedMask;
        bool hiresSprites = HiresSprites;
        int limit = hiresSprites ? Width : LoresWidth;
        int width = SpriteWidth;
        _composedHires = hiresSprites;
        Array.Clear(_spriteColour, 0, limit);
        Array.Clear(_spritePresence, 0, limit);
        _spanLo = int.MaxValue; _spanHi = 0;
        for (int pair = 3; pair >= 0; pair--)
        {
            if (((_spriteCtl[2 * pair + 1] >> 7) & 1) != 0) { ComposeAttached(pair, width, limit, hiresSprites); continue; } // ATT on the odd sprite
            if (((_armedMask >> (2 * pair + 1)) & 1) != 0) ComposeSingle(2 * pair + 1, pair, IncludeOdd(pair), width, limit, hiresSprites);
            if (((_armedMask >> (2 * pair)) & 1) != 0) ComposeSingle(2 * pair, pair, true, width, limit, hiresSprites);
        }
        _spritesDirty = false;
    }

    // Colours bank + pair * 4 + value (bank is 16 on OCS/ECS, or BPLCON4 ESPRM/OSPRM << 4 on AGA); a pixel of value 0 is transparent.
    private void ComposeSingle(int sprite, int pair, bool counted, int width, int limit, bool hiresSprites)
    {
        int x0 = HStart(sprite) - SpriteHStartOffset;
        if (hiresSprites) x0 <<= 1;
        int lo = Math.Max(x0, 0), hi = Math.Min(x0 + width, limit);
        if (lo >= hi) return;
        byte bit = (byte)(1 << pair);
        int bank = IsAga ? (((sprite & 1) == 0 ? (_bplcon4 >> 4) : _bplcon4) & 0xF) << 4 : 16;
        ulong dataA = _spriteDataA[sprite], dataB = _spriteDataB[sprite];
        for (int x = lo; x < hi; x++)
        {
            int value = PixelValue(dataA, dataB, x - x0);
            if (value == 0) continue;
            _spriteColour[x] = (byte)(bank + 4 * pair + value);
            _spritePair[x] = (byte)pair;
            if (counted) _spritePresence[x] |= bit;
        }
        ExtendSpan(lo, hi);
    }

    // One 4-bit value per pixel: the odd sprite's 2 bits above the even sprite's. Colours bank + value (odd bank on AGA).
    private void ComposeAttached(int pair, int width, int limit, bool hiresSprites)
    {
        int even = 2 * pair, odd = even + 1;
        if (((_armedMask >> even) & 1) == 0 && ((_armedMask >> odd) & 1) == 0) return;
        int evenX0 = HStart(even) - SpriteHStartOffset;
        int oddX0 = HStart(odd) - SpriteHStartOffset;
        if (hiresSprites) { evenX0 <<= 1; oddX0 <<= 1; }
        int lo = Math.Max(Math.Min(evenX0, oddX0), 0);
        int hi = Math.Min(Math.Max(evenX0, oddX0) + width, limit);
        byte bit = (byte)(1 << pair);
        bool counted = IncludeOdd(pair);
        int bank = IsAga ? (_bplcon4 & 0xF) << 4 : 16;
        for (int x = lo; x < hi; x++)
        {
            int evenValue = SpriteValue(even, x, width, hiresSprites), oddValue = SpriteValue(odd, x, width, hiresSprites);
            if (evenValue != 0) _spritePresence[x] |= bit;
            if (oddValue != 0 && counted) _spritePresence[x] |= bit;
            int value = evenValue | (oddValue << 2);
            if (value == 0) continue;
            _spriteColour[x] = (byte)(bank + value);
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
    private bool AnyPlayfieldCollisionMask() =>
        ((_oddHit256[0] & _evenHit256[0]) | (_oddHit256[1] & _evenHit256[1]) | (_oddHit256[2] & _evenHit256[2]) | (_oddHit256[3] & _evenHit256[3])) != 0;

    private void CollideSprites(bool hires, bool fetching, int left, int right)
    {
        ushort bits = _clxdat;
        if (_composedHires)
        {
            int fromH = Math.Max(_spanLo, left);
            int toH = Math.Min(_spanHi, right);
            for (int dot = fromH; dot < toH; dot++)
            {
                int members = _spritePresence[dot];
                if (members == 0) continue;
                bits |= SpriteSpriteBits[members];
                int value = PfValue(hires ? dot : (dot >> 1), fetching);
                int bank = value >> 6;
                if (((_oddHit256[bank] >> value) & 1) != 0) bits |= (ushort)(members << 1);
                if (((_evenHit256[bank] >> value) & 1) != 0) bits |= (ushort)(members << 5);
            }
            _clxdat = bits;
            return;
        }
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
                    int bank = value >> 6;
                    if (((_oddHit256[bank] >> value) & 1) != 0) bits |= (ushort)(members << 1);
                    if (((_evenHit256[bank] >> value) & 1) != 0) bits |= (ushort)(members << 5);
                }
            }
            else
            {
                int value = PfValue(x, fetching);
                int bank = value >> 6;
                if (((_oddHit256[bank] >> value) & 1) != 0) bits |= (ushort)(members << 1);
                if (((_evenHit256[bank] >> value) & 1) != 0) bits |= (ushort)(members << 5);
            }
        }
        _clxdat = bits;
    }

    // CLXDAT bit 0: the odd and even planes match at one pixel. Sticky until CLXDAT is read, so the scan stops at the first hit.
    // perf-reviewed 2026-12-09: no plane enabled makes every value match; collision search is clipped to DIW and keeps a full-window span fast path.
    private void PlayfieldCollision(bool fetching, int width, bool hires, int left, int right)
    {
        if (left >= right) return;
        if (!fetching) { if (((_oddHit256[0] & _evenHit256[0]) & 1) != 0) _clxdat |= 1; return; }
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
        {
            int v = pixels[i];
            int bank = v >> 6;
            if ((((_oddHit256[bank] & _evenHit256[bank]) >> v) & 1) != 0) { _clxdat |= 1; return; }
        }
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
        if ((_clxdat & 1) == 0 && AnyPlayfieldCollisionMask()) PlayfieldCollision(fetching, hires ? Width : Width / 2, hires, left, right);
    }

    // Sprites are drawn in front of or behind the playfield by the PF1P/PF2P priorities: pairs below the value are in front.
    // The background counts as value 8 (in front of everything). Clipped to the display window and segment.
    // perf-reviewed 2026-12-08: visits only the pixels a sprite touched on this line, within the display window.
    private void OverlaySprites(Span<uint> output, bool hires, Mode mode, bool fetching, int left, int right)
    {
        if (_composedHires)
        {
            int fromH = Math.Max(_spanLo, left), toH = Math.Min(_spanHi, right);
            for (int dot = fromH; dot < toH; dot++)
            {
                byte colour = _spriteColour[dot];
                if (colour == 0) continue;
                int pair = _spritePair[dot];
                int limit = fetching ? FrontLimit(PfValue(hires ? dot : (dot >> 1), true), mode) : 8;
                if (pair < limit) output[dot] = _argb[colour];
            }
            return;
        }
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
            if (IsAga)
            {
                int p1 = DualPf1_8[value], p2 = DualPf2_8[value];
                if (p1 == 0 && p2 == 0) return 8;
                bool pf2Front = (_bplcon2 & Pf2PriorityBit) != 0;
                return p2 != 0 && (pf2Front || p1 == 0) ? pf2 : pf1;
            }
            int index = (_bplcon2 & Pf2PriorityBit) != 0 ? DualPf2Front[value] : DualPf1Front[value];
            return index == 0 ? 8 : index >= 8 ? pf2 : pf1;
        }
        return value != 0 ? pf2 : 8; // single playfield: PF2P applies
    }

    private void DisplayWindowDots(out int left, out int right)
    {
        int hStart = (_diwStrt & 0xFF) | (_diwHighStartValid ? ((_diwHigh & 0x0020) << 3) : 0);
        int hStop = (_diwStop & 0xFF) | (_diwHighStopValid ? ((_diwHigh & 0x2000) >> 5) : 0x100);
        int diwStart = (hStart - 0x81) * 2, diwStop = (hStop - 0x81) * 2;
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
        _clxcon = _clxcon2 = _clxdat = 0;
        _spritesDirty = true;
        _composedHires = false;
        UpdateCollisionMasks();
    }

    private AmigaSpriteSnapshot CaptureSprites()
    {
        bool[] armed = new bool[SpriteCount];
        ushort[] dataA16 = new ushort[SpriteCount];
        ushort[] dataB16 = new ushort[SpriteCount];
        for (int sprite = 0; sprite < SpriteCount; sprite++)
        {
            armed[sprite] = ((_armedMask >> sprite) & 1) != 0;
            dataA16[sprite] = (ushort)(_spriteDataA[sprite] >> 48);
            dataB16[sprite] = (ushort)(_spriteDataB[sprite] >> 48);
        }
        return new((uint[])_spritePointers.Clone(), (ushort[])_spritePos.Clone(), (ushort[])_spriteCtl.Clone(),
            dataA16, dataB16, armed, (byte[])_spriteState.Clone(), _clxcon, _clxdat,
            IsAga ? (ulong[])_spriteDataA.Clone() : null, IsAga ? (ulong[])_spriteDataB.Clone() : null);
    }

    private void RestoreSprites(AmigaSpriteSnapshot s)
    {
        if (s.Pointers.Length != SpriteCount || s.Pos.Length != SpriteCount || s.Ctl.Length != SpriteCount
            || s.DataA.Length != SpriteCount || s.DataB.Length != SpriteCount || s.Armed.Length != SpriteCount || s.State.Length != SpriteCount)
            throw new ArgumentException("Invalid Amiga sprite snapshot.");
        s.Pointers.CopyTo(_spritePointers, 0);
        s.Pos.CopyTo(_spritePos, 0); s.Ctl.CopyTo(_spriteCtl, 0);
        if (s.DataA64 is { Length: SpriteCount } a64 && s.DataB64 is { Length: SpriteCount } b64)
        {
            a64.CopyTo(_spriteDataA, 0);
            b64.CopyTo(_spriteDataB, 0);
        }
        else
        {
            for (int sprite = 0; sprite < SpriteCount; sprite++)
            {
                _spriteDataA[sprite] = (ulong)s.DataA[sprite] << 48;
                _spriteDataB[sprite] = (ulong)s.DataB[sprite] << 48;
            }
        }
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
