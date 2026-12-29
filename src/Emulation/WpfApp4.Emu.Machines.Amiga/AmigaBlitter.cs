namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaBlitterSnapshot(ushort Con0, ushort Con1, ushort Afwm, ushort Alwm,
    uint PtC, uint PtB, uint PtA, uint PtD, short ModC, short ModB, short ModA, short ModD,
    ushort Cdat, ushort Bdat, ushort BHold, ushort Adat, ushort Size, bool Pending, bool Busy, long Remaining, bool Zero,
    bool LineMode = false, int Height = 0, int Width = 0, int Row = 0, int Col = 0,
    ushort APrev = 0, ushort BPrev = 0, bool Carry = false, bool PendingD = false,
    uint DAddr = 0, ushort DValue = 0, bool LineBlocked = false, long StepCycles = 0, int CyclesPerStep = 0);

/// <summary>
/// OCS blitter (Amiga Hardware Reference Manual, chapter 6). Executes word-by-word (area mode) or pixel-by-pixel
/// (line mode) as DMA slots are granted via <see cref="Count"/>, clearing BBUSY and raising BLIT IRQ on completion.
/// </summary>
public sealed class AmigaBlitter
{
    // Pointers address chip RAM words: bit 0 ignored, the rest wraps at the chip RAM size.
    private uint _evenChipMask = AmigaProfile.ChipRamBytes - 2;
    private int _ecsHeight;
    private bool _ecsOverrideSize;
    private int _ecsWidth;
    internal bool IsEcs { get; set; }

    private byte[] _chipRam = [];
    private ushort _con0, _con1, _afwm = 0xFFFF, _alwm = 0xFFFF;
    private uint _ptC, _ptB, _ptA, _ptD;
    private short _modC, _modB, _modA, _modD;
    private ushort _cdat, _bdat, _bHold, _adat, _size;
    private bool _pending, _busy, _zero = true;
    private long _remaining, _stepCycles;
    private bool _lineMode, _carry, _pendingD, _lineBlocked;
    private int _height, _width, _row, _col, _cyclesPerStep;
    private ushort _aPrev, _bPrev, _dValue;
    private uint _dAddr;

    /// <summary>BBUSY: a blit is currently pending DMA or executing.</summary>
    public bool Busy => _busy;
    /// <summary>BZERO: true while every result word of the current or last blit was zero.</summary>
    public bool Zero => _zero;
    internal long Remaining => _remaining;
    /// <summary>True for line mode and area blits (single-channel and 2/3-channel combinations) that naturally leave idle DMA cycles and never hit 3 consecutive bus cycles.</summary>
    internal bool UsesHalfBusBandwidth => _lineMode || ((_con0 & 0x0F00) is 0x0100 or 0x0200 or 0x0300 or 0x0400 or 0x0500 or 0x0600 or 0x0700 or 0x0800 or 0x0C00);

    internal void Attach(byte[] chipRam)
    {
        _chipRam = chipRam;
        _evenChipMask = chipRam.Length >= 2 ? (uint)(chipRam.Length - 2) : 0;
    }

    /// <summary>Handles the blitter registers; false for any other offset. A BLTSIZE write starts the blit when DMA allows.</summary>
    public bool WriteRegister(ushort offset, ushort value, ushort dmacon)
    {
        switch (offset)
        {
            case 0x040: _con0 = value; return true;
            case 0x042: _con1 = value; return true;
            case 0x044: _afwm = value; return true;
            case 0x046: _alwm = value; return true;
            case 0x048: _ptC = (_ptC & 0xFFFF) | ((uint)value << 16); return true;
            case 0x04A: _ptC = (_ptC & 0xFFFF0000) | value; return true;
            case 0x04C: _ptB = (_ptB & 0xFFFF) | ((uint)value << 16); return true;
            case 0x04E: _ptB = (_ptB & 0xFFFF0000) | value; return true;
            case 0x050: _ptA = (_ptA & 0xFFFF) | ((uint)value << 16); return true;
            case 0x052: _ptA = (_ptA & 0xFFFF0000) | value; return true;
            case 0x054: _ptD = (_ptD & 0xFFFF) | ((uint)value << 16); return true;
            case 0x056: _ptD = (_ptD & 0xFFFF0000) | value; return true;
            case 0x058: _size = value; _ecsOverrideSize = false; _busy = true; _pending = true; DmaChanged(dmacon); return true;
            case 0x05A: // BLTCON0L (ECS): updates only low byte (LF minterms) of BLTCON0 without touching ASH/USEA..D
                if (!IsEcs) return false;
                _con0 = (ushort)((_con0 & 0xFF00) | (value & 0x00FF));
                return true;
            case 0x05C:
                if (!IsEcs) return false;
                _ecsHeight = value & 0x7FFF;
                return true;
            case 0x05E:
                if (!IsEcs) return false;
                _ecsWidth = value & 0x07FF;
                _ecsOverrideSize = true;
                _busy = true;
                _pending = true;
                DmaChanged(dmacon);
                return true;
            case 0x060: _modC = (short)(value & 0xFFFE); return true;
            case 0x062: _modB = (short)(value & 0xFFFE); return true;
            case 0x064: _modA = (short)(value & 0xFFFE); return true;
            case 0x066: _modD = (short)(value & 0xFFFE); return true;
            case 0x070: _cdat = value; return true;
            case 0x072: _bHold = Shift(_bdat, value, (_con1 >> 12) & 15, (_con1 & 2) != 0); _bdat = value; return true; // shifts in the previous word's bits
            case 0x074: _adat = value; return true;
            default: return false;
        }
    }

    /// <summary>DMACON changed: a pending BLTSIZE starts once DMAEN and BLTEN are both set.</summary>
    public void DmaChanged(ushort dmacon)
    {
        if (_pending && (dmacon & 0x0240) == 0x0240) Start();
    }

    /// <summary>Steps the blitter by granted DMA cycles while DMAEN and BLTEN are both set; true on the step BBUSY clears.</summary>
    // perf-reviewed 2026-12-27: 0 B allocation; steps directly in place without temporary buffers.
    internal bool Count(long cycles, ushort dmacon)
    {
        if (!_busy || _pending || (dmacon & 0x0240) != 0x0240 || cycles <= 0) return false;
        _remaining = Math.Max(0, _remaining - cycles);
        if (_cyclesPerStep <= 0)
        {
            if (_remaining > 0) return false;
            _busy = false;
            return true;
        }
        _stepCycles += cycles;
        while (_stepCycles >= _cyclesPerStep && _busy)
        {
            _stepCycles -= _cyclesPerStep;
            if (_lineMode ? StepLinePixel() : StepAreaWord()) return true;
        }
        return false;
    }

    public void Reset()
    {
        _con0 = _con1 = _cdat = _bdat = _bHold = _adat = _size = 0;
        _afwm = _alwm = 0xFFFF;
        _ptC = _ptB = _ptA = _ptD = 0;
        _modC = _modB = _modA = _modD = 0;
        _pending = _busy = false; _zero = true; _remaining = _stepCycles = 0;
        _lineMode = _carry = _pendingD = _lineBlocked = _ecsOverrideSize = false;
        _height = _width = _row = _col = _cyclesPerStep = _ecsHeight = _ecsWidth = 0;
        _aPrev = _bPrev = _dValue = 0;
        _dAddr = 0;
    }

    public AmigaBlitterSnapshot Capture() => new(_con0, _con1, _afwm, _alwm, _ptC, _ptB, _ptA, _ptD,
        _modC, _modB, _modA, _modD, _cdat, _bdat, _bHold, _adat, _size, _pending, _busy, _remaining, _zero,
        _lineMode, _height, _width, _row, _col, _aPrev, _bPrev, _carry, _pendingD, _dAddr, _dValue,
        _lineBlocked, _stepCycles, _cyclesPerStep);

    public void Restore(AmigaBlitterSnapshot s)
    {
        (_con0, _con1, _afwm, _alwm) = (s.Con0, s.Con1, s.Afwm, s.Alwm);
        (_ptC, _ptB, _ptA, _ptD) = (s.PtC, s.PtB, s.PtA, s.PtD);
        (_modC, _modB, _modA, _modD) = (s.ModC, s.ModB, s.ModA, s.ModD);
        (_cdat, _bdat, _bHold, _adat, _size) = (s.Cdat, s.Bdat, s.BHold, s.Adat, s.Size);
        (_pending, _busy, _remaining, _zero) = (s.Pending, s.Busy, s.Remaining, s.Zero);
        (_lineMode, _height, _width, _row, _col) = (s.LineMode, s.Height, s.Width, s.Row, s.Col);
        (_aPrev, _bPrev, _carry, _pendingD, _dAddr, _dValue) = (s.APrev, s.BPrev, s.Carry, s.PendingD, s.DAddr, s.DValue);
        (_lineBlocked, _stepCycles, _cyclesPerStep) = (s.LineBlocked, s.StepCycles, s.CyclesPerStep);
    }

    private void Start()
    {
        _pending = false; _zero = true;
        int height = _ecsOverrideSize
            ? (_ecsHeight == 0 ? 32768 : _ecsHeight)
            : ((_size >> 6) & 0x3FF);
        if (!_ecsOverrideSize && height == 0) height = 1024;
        _row = 0;
        _col = 0;
        _pendingD = false;
        _dAddr = 0;
        _dValue = 0;
        _stepCycles = 0;
        if ((_con1 & 1) != 0)
        {
            _lineMode = true;
            _height = height;
            _width = 1;
            _lineBlocked = false;
            _cyclesPerStep = 8; // 8 CPU cycles (4 DMA slots) per pixel
            _remaining = height * 8L;
        }
        else
        {
            int width = _ecsOverrideSize
                ? (_ecsWidth == 0 ? 2048 : _ecsWidth)
                : (_size & 0x3F);
            if (!_ecsOverrideSize && width == 0) width = 64;
            _ecsOverrideSize = false;
            _lineMode = false;
            _height = height;
            _width = width;
            _aPrev = 0;
            _bPrev = 0;
            _carry = (_con1 & 4) != 0; // FCI starts every line
            _cyclesPerStep = 4 + ((_con0 & 0x400) != 0 ? 2 : 0) + ((_con0 & 0x300) == 0x300 ? 2 : 0);
            _remaining = (long)height * width * _cyclesPerStep;
        }
        _busy = true;
    }

    private bool StepAreaWord()
    {
        bool useA = (_con0 & 0x800) != 0, useB = (_con0 & 0x400) != 0, useC = (_con0 & 0x200) != 0, useD = (_con0 & 0x100) != 0;
        bool desc = (_con1 & 2) != 0, fill = (_con1 & 0x18) != 0, inclusive = (_con1 & 8) != 0;
        int ash = (_con0 >> 12) & 15, bsh = (_con1 >> 12) & 15;
        uint step = desc ? 0xFFFFFFFEu : 2u;
        ushort lf = (ushort)(_con0 & 0xFF);

        ushort a = _adat;
        if (useA) { a = ReadWord(_ptA); _ptA = Advance(_ptA, step); _adat = a; } // the DMA word lands in BLTADAT before masking
        ushort masked = a;
        if (_col == 0) masked &= _afwm;
        if (_col == _width - 1) masked &= _alwm;
        ushort aShifted = Shift(_aPrev, masked, ash, desc);
        _aPrev = masked;
        ushort b = _bHold;
        if (useB)
        {
            ushort braw = ReadWord(_ptB); _ptB = Advance(_ptB, step);
            _bdat = braw;
            b = Shift(_bPrev, braw, bsh, desc);
            _bHold = b;
            _bPrev = braw;
        }
        ushort c = _cdat;
        if (useC) { c = ReadWord(_ptC); _ptC = Advance(_ptC, step); _cdat = c; }
        // The D write lags one word: this word's sources are read before the previous result goes out.
        if (_pendingD) WriteWord(_dAddr, _dValue);
        ushort d = Minterm(aShifted, b, c, lf);
        if (fill) d = Fill(d, ref _carry, inclusive);
        if (d != 0) _zero = false;
        _pendingD = useD;
        if (useD) { _dAddr = _ptD; _dValue = d; _ptD = Advance(_ptD, step); }

        _col++;
        if (_col == _width)
        {
            _col = 0;
            if (useA) _ptA = Advance(_ptA, Modulo(_modA, desc));
            if (useB) _ptB = Advance(_ptB, Modulo(_modB, desc));
            if (useC) _ptC = Advance(_ptC, Modulo(_modC, desc));
            if (useD) _ptD = Advance(_ptD, Modulo(_modD, desc));
            _row++;
            if (_row == _height)
            {
                if (_pendingD) { WriteWord(_dAddr, _dValue); _pendingD = false; }
                _busy = false;
                return true;
            }
            _carry = (_con1 & 4) != 0; // FCI starts every line
        }
        return false;
    }

    private bool StepLinePixel()
    {
        bool sign = (_con1 & 0x40) != 0, sud = (_con1 & 0x10) != 0, sul = (_con1 & 8) != 0, aul = (_con1 & 4) != 0, sing = (_con1 & 2) != 0;
        bool useA = (_con0 & 0x800) != 0, useC = (_con0 & 0x200) != 0;
        ushort lf = (ushort)(_con0 & 0xFF);
        ushort apt = (ushort)_ptA;
        int bsh = (_con1 >> 12) & 15;
        int ash = (_con0 >> 12) & 15;

        ushort a = _lineBlocked ? (ushort)0 : (ushort)((_adat & _afwm) >> ash);
        ushort b = ((_bdat >> bsh) & 1) != 0 ? (ushort)0xFFFF : (ushort)0;
        bsh = (bsh - 1) & 15;
        if (useC)
        {
            ushort c = ReadWord(_ptC);
            _cdat = c;
            ushort d = Minterm(a, b, c, lf);
            if (d != 0) _zero = false;
            if (_row == 0) WriteWord(_ptD, d); else WriteWord(_ptC, d); // USEC off draws nothing
        }
        if (sing) _lineBlocked = true;
        // USEA off: the accumulator is left alone, so SIGN stays and only the minor/major steps run.
        if (sign) { if (useA) apt = (ushort)(apt + _modB); }
        else { if (useA) apt = (ushort)(apt + _modA); LineStep(sud, sul, ref _lineBlocked); }
        LineStep(!sud, aul, ref _lineBlocked);
        if (useA) sign = (short)apt < 0;

        _con1 = (ushort)((bsh << 12) | (sign ? 0x40 : 0) | (_con1 & 0x0FBF));
        _ptA = (_ptA & 0xFFFF0000) | apt;

        _row++;
        if (_row == _height)
        {
            if (useC) _ptD = _ptC; // BLTDPT ends at BLTCPT once pixels were written
            _busy = false;
            return true;
        }
        return false;
    }

    // Vertical: CPT moves by CMOD (minus = up). Horizontal: ASH moves and CPT moves a word when ASH wraps.
    private void LineStep(bool vertical, bool minus, ref bool blocked)
    {
        if (vertical)
        {
            uint delta = (uint)(int)_modC;
            _ptC = Advance(_ptC, minus ? 0u - delta : delta);
            blocked = false; // SING: the next pixel starts a new raster row
            return;
        }
        int ash = (_con0 >> 12) & 15;
        if (!minus)
        {
            ash = (ash + 1) & 15;
            if (ash == 0) _ptC = Advance(_ptC, 2u);
        }
        else if (ash == 0)
        {
            ash = 15;
            _ptC = Advance(_ptC, 0xFFFFFFFEu);
        }
        else ash--;
        _con0 = (ushort)((_con0 & 0x0FFF) | (ash << 12));
    }

    private ushort ReadWord(uint address)
    {
        int i = (int)(address & _evenChipMask);
        return (ushort)((_chipRam[i] << 8) | _chipRam[i + 1]);
    }

    private void WriteWord(uint address, ushort value)
    {
        int i = (int)(address & _evenChipMask);
        _chipRam[i] = (byte)(value >> 8);
        _chipRam[i + 1] = (byte)value;
    }

    private uint Advance(uint pointer, uint delta) => (pointer + delta) & _evenChipMask;

    private static uint Modulo(short modulo, bool desc) => desc ? 0u - (uint)(int)modulo : (uint)(int)modulo;

    /// <summary>Ascending: (prev:cur) shifted right; descending: (cur:prev) shifted right by 16 - sh. Low 16 bits.</summary>
    private static ushort Shift(ushort prev, ushort cur, int sh, bool desc) =>
        desc ? (ushort)((((uint)cur << 16) | prev) >> (16 - sh)) : (ushort)((((uint)prev << 16) | cur) >> sh);

    /// <summary>LF bit (A*4 + B*2 + C) selects each combination; each term is an AND of one LF mask and the three sources.</summary>
    // perf-reviewed 2026-12-08: branch-free, eight LF masks; with Fill, 4096-word blit 339.2 -> 122.6 us, 0 B.
    private static ushort Minterm(int a, int b, int c, int lf)
    {
        int na = ~a, nb = ~b, nc = ~c;
        int d = (-(lf & 1) & na & nb & nc)
              | (-((lf >> 1) & 1) & na & nb & c)
              | (-((lf >> 2) & 1) & na & b & nc)
              | (-((lf >> 3) & 1) & na & b & c)
              | (-((lf >> 4) & 1) & a & nb & nc)
              | (-((lf >> 5) & 1) & a & nb & c)
              | (-((lf >> 6) & 1) & a & b & nc)
              | (-((lf >> 7) & 1) & a & b & c);
        return (ushort)d;
    }

    /// <summary>
    /// Fill runs from bit 0 up. Carry into bit i is carry-in XOR the parity of bits 0..i-1, so the parity comes from
    /// a prefix XOR (x ^= x shifted left by 1, 2, 4 and 8). Inclusive gives value | carry, exclusive gives value ^ carry.
    /// </summary>
    // perf-reviewed 2026-12-08: prefix XOR, no loop; measured together with Minterm (339.2 -> 122.6 us per blit).
    private static ushort Fill(ushort value, ref bool carry, bool inclusive)
    {
        uint x = value;
        x ^= x << 1; x ^= x << 2; x ^= x << 4; x ^= x << 8;
        uint carries = ((x << 1) ^ (carry ? 0xFFFFu : 0u)) & 0xFFFFu;
        carry ^= ((x >> 15) & 1) != 0;
        return (ushort)(inclusive ? value | carries : value ^ carries);
    }
}
