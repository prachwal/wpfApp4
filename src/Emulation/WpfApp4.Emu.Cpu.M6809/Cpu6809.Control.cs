namespace WpfApp4.Emu.Cpu.M6809;

public sealed partial class Cpu6809
{
    private int Branch(int condition, sbyte displacement)
    {
        if (Condition(condition)) _pc = (ushort)(_pc + displacement);
        return 3;
    }

    private int LongBranch(int condition)
    {
        var displacement = (short)Fetch16();
        if (condition == 0) _pc = (ushort)(_pc + displacement);
        else if (condition == 1) return 5;
        else if (Condition(condition)) { _pc = (ushort)(_pc + displacement); return 6; }
        return 5;
    }

    private bool Condition(int code)
    {
        var c = (_cc & C) != 0; var v = (_cc & V) != 0;
        var z = (_cc & Z) != 0; var n = (_cc & N) != 0;
        return code switch
        {
            0 => true, 1 => false, 2 => !c && !z, 3 => c || z, 4 => !c,
            5 => c, 6 => !z, 7 => z, 8 => !v, 9 => v, 10 => !n,
            11 => n, 12 => n == v, 13 => n != v, 14 => !z && n == v,
            15 => z || n != v, _ => false
        };
    }

    private int Lea(byte opcode)
    {
        var ea = EffectiveAddress(2, out var extra);
        switch (opcode & 3)
        {
            case 0: _x = ea; SetZ16(ea); break;
            case 1: _y = ea; SetZ16(ea); break;
            case 2: _s = ea; _nmiArmed = true; break;
            case 3: _u = ea; break;
        }
        return 4 + extra;
    }

    private int Stack(byte opcode)
    {
        var mask = Fetch8();
        var useS = (opcode & 2) == 0;
        ref ushort sp = ref useS ? ref _s : ref _u;
        var other = useS ? _u : _s;
        if ((opcode & 1) == 0)
        {
            var count = 0;
            for (var bit = 0; bit < 8; bit++) if ((mask & (1 << bit)) != 0) count += bit is 4 or 5 or 6 or 7 ? 2 : 1;
            if ((mask & 0x80) != 0) Push16(ref sp, _pc);
            if ((mask & 0x40) != 0) Push16(ref sp, other);
            if ((mask & 0x20) != 0) Push16(ref sp, _y);
            if ((mask & 0x10) != 0) Push16(ref sp, _x);
            if ((mask & 0x08) != 0) Push(ref sp, _dp);
            if ((mask & 0x04) != 0) Push(ref sp, _b);
            if ((mask & 0x02) != 0) Push(ref sp, _a);
            if ((mask & 0x01) != 0) Push(ref sp, _cc);
            return 5 + count;
        }
        var cycles = 5;
        if ((mask & 1) != 0) { _cc = Pull(ref sp); cycles++; }
        if ((mask & 2) != 0) { _a = Pull(ref sp); cycles++; }
        if ((mask & 4) != 0) { _b = Pull(ref sp); cycles++; }
        if ((mask & 8) != 0) { _dp = Pull(ref sp); cycles++; }
        if ((mask & 0x10) != 0) { _x = Pull16(ref sp); cycles += 2; }
        if ((mask & 0x20) != 0) { _y = Pull16(ref sp); cycles += 2; }
        if ((mask & 0x40) != 0) { if (useS) _u = Pull16(ref sp); else { _s = Pull16(ref sp); _nmiArmed = true; } cycles += 2; }
        if ((mask & 0x80) != 0) { _pc = Pull16(ref sp); cycles += 2; }
        return cycles;
    }

    private int Transfer(byte opcode)
    {
        var post = Fetch8();
        var srcSelector = (post >> 4) & 15;
        var dstSelector = post & 15;
        var src = ReadTransferRegister(srcSelector);
        if ((opcode & 1) == 0)
        {
            var dst = ReadTransferRegister(dstSelector);
            WriteTransferRegister(srcSelector, ConvertTransferValue(dstSelector, srcSelector, dst));
            WriteTransferRegister(dstSelector, ConvertTransferValue(srcSelector, dstSelector, src));
        }
        else WriteTransferRegister(dstSelector, ConvertTransferValue(srcSelector, dstSelector, src));
        return (opcode & 1) == 0 ? 8 : 6;
    }

    private static ushort ConvertTransferValue(int source, int destination, ushort value) =>
        TransferRegisterIs8Bit(source) && !TransferRegisterIs8Bit(destination)
            ? (ushort)(short)(sbyte)value
            : value;

    private static bool TransferRegisterIs8Bit(int selector) => selector is 8 or 9 or 10 or 11;

    private ushort ReadTransferRegister(int selector) => selector switch
    {
        0 => D, 1 => _x, 2 => _y, 3 => _u, 4 => _s, 5 => _pc,
        8 => _a, 9 => _b, 10 => _cc, 11 => _dp, _ => 0xFFFF
    };

    private void WriteTransferRegister(int selector, ushort value)
    {
        switch (selector)
        {
            case 0: D = value; break; case 1: _x = value; break; case 2: _y = value; break;
            case 3: _u = value; break; case 4: _s = value; _nmiArmed = true; break;
            case 5: _pc = value; break; case 8: _a = (byte)value; break;
            case 9: _b = (byte)value; break; case 10: _cc = (byte)value; break; case 11: _dp = (byte)value; break;
        }
    }

    private int ServiceInterrupt()
    {
        ushort vector;
        var fast = false;
        if (_nmiPending && _nmiArmed) { _nmiPending = false; vector = 0xFFFC; }
        else if (_firq && (_cc & F) == 0) { vector = 0xFFF6; fast = true; }
        else if (_irq && (_cc & I) == 0) vector = 0xFFF8;
        else return 0;

        _sync = false;
        var alreadyStacked = _cwai;
        if (!alreadyStacked)
        {
            if (fast)
            {
                _cc &= unchecked((byte)~E);
                Push16(ref _s, _pc); Push(ref _s, _cc);
            }
            else StackFull();
        }
        _cwai = false;
        _cc |= I;
        if (vector != 0xFFF8) _cc |= F;
        _pc = Read16(vector);
        return alreadyStacked ? 7 : fast ? 10 : 19;
    }

    private void StackFull()
    {
        _cc |= E;
        Push16(ref _s, _pc); Push16(ref _s, _u); Push16(ref _s, _y); Push16(ref _s, _x);
        Push(ref _s, _dp); Push(ref _s, _b); Push(ref _s, _a); Push(ref _s, _cc);
    }

    private int RestoreInterruptFrame()
    {
        _cc = Pull(ref _s);
        if ((_cc & E) != 0)
        {
            _a = Pull(ref _s); _b = Pull(ref _s); _dp = Pull(ref _s);
            _x = Pull16(ref _s); _y = Pull16(ref _s); _u = Pull16(ref _s);
            _pc = Pull16(ref _s);
            return 15;
        }
        _pc = Pull16(ref _s);
        return 6;
    }

    private void SoftwareInterrupt(ushort vector, bool mask)
    {
        StackFull();
        if (mask) _cc |= I | F;
        _pc = Read16(vector);
    }

    private void DecimalAdjust()
    {
        var correction = 0;
        var oldCarry = (_cc & C) != 0;
        if ((_a & 0x0F) > 9 || (_cc & H) != 0) correction |= 0x06;
        if (_a > 0x99 || (_cc & C) != 0 || ((_a & 0xF0) > 0x80 && (_a & 0x0F) > 9)) correction |= 0x60;
        var result = _a + correction;
        _a = (byte)result;
        _cc = (byte)((_cc & ~(N | Z | V | C)) | (_a == 0 ? Z : 0) | ((_a & 0x80) != 0 ? N : 0) | (oldCarry || result > 255 ? C : 0));
    }

    private void Compare16(ushort left, ushort right)
    {
        var result = (ushort)(left - right);
        _cc = (byte)((_cc & ~(N | Z | V | C)) | (result == 0 ? Z : 0) | ((result & 0x8000) != 0 ? N : 0) |
            (((left ^ right) & (left ^ result) & 0x8000) != 0 ? V : 0) | (left < right ? C : 0));
    }

    private void SetNZ8(byte value) => _cc = (byte)((_cc & ~(N | Z)) | (value == 0 ? Z : 0) | ((value & 0x80) != 0 ? N : 0));
    private void SetNZ16(ushort value) => _cc = (byte)((_cc & ~(N | Z)) | (value == 0 ? Z : 0) | ((value & 0x8000) != 0 ? N : 0));
    private void SetZ16(ushort value) => _cc = (byte)((_cc & ~Z) | (value == 0 ? Z : 0));
    private byte Logic8(byte value) { _cc &= unchecked((byte)~V); SetNZ8(value); return value; }
    private void SetAcc8(bool isB, byte value) { if (isB) _b = value; else _a = value; }
    private byte Sub8(byte left, byte right, bool carry)
    {
        var borrow = carry && (_cc & C) != 0 ? 1 : 0; var wide = left - right - borrow; var r = (byte)wide;
        _cc = (byte)((_cc & ~(N | Z | V | C)) | (r == 0 ? Z : 0) | ((r & 0x80) != 0 ? N : 0) |
            (((left ^ right) & (left ^ r) & 0x80) != 0 ? V : 0) | (wide < 0 ? C : 0)); return r;
    }
    private byte Add8(byte left, byte right, bool carry)
    {
        var ci = carry && (_cc & C) != 0 ? 1 : 0; var wide = left + right + ci; var r = (byte)wide;
        _cc = (byte)((_cc & ~(N | Z | V | C | H)) | (r == 0 ? Z : 0) | ((r & 0x80) != 0 ? N : 0) |
            ((~(left ^ right) & (left ^ r) & 0x80) != 0 ? V : 0) | (wide > 255 ? C : 0) |
            (((left & 15) + (right & 15) + ci) > 15 ? H : 0)); return r;
    }
    private void Compare8(byte left, byte right) => _ = Sub8(left, right, false);
}
