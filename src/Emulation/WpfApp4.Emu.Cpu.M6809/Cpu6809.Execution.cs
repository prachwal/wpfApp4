namespace WpfApp4.Emu.Cpu.M6809;

public sealed partial class Cpu6809
{
    private int Execute(byte op)
    {
        if (op is >= 0x20 and <= 0x2F) return Branch(op & 15, (sbyte)Fetch8());
        if (op is >= 0x30 and <= 0x33) return Lea(op);
        if (op is >= 0x34 and <= 0x37) return Stack(op);
        if (op is >= 0x40 and <= 0x5F) return UnaryAccumulator(op);
        if (op is >= 0x60 and <= 0x7F) return UnaryMemory(op);
        if (op is >= 0x80) return ArithmeticGroup(op);

        switch (op)
        {
            case 0x00: return UnaryMemoryDirect(0);
            case 0x03: return UnaryMemoryDirect(3);
            case 0x04: return UnaryMemoryDirect(4);
            case 0x06: return UnaryMemoryDirect(6);
            case 0x07: return UnaryMemoryDirect(7);
            case 0x08: return UnaryMemoryDirect(8);
            case 0x09: return UnaryMemoryDirect(9);
            case 0x0A: return UnaryMemoryDirect(10);
            case 0x0C: return UnaryMemoryDirect(12);
            case 0x0D: return UnaryMemoryDirect(13);
            case 0x0E: _pc = Direct(); return 3;
            case 0x0F: return UnaryMemoryDirect(15);
            case 0x12: return 2;
            case 0x13: _sync = true; return 4;
            case 0x16: { var displacement = (short)Fetch16(); _pc = (ushort)(_pc + displacement); return 5; }
            case 0x17: { var displacement = (short)Fetch16(); var target = (ushort)(_pc + displacement); Push16(ref _s, _pc); _pc = target; return 9; }
            case 0x19: DecimalAdjust(); return 2;
            case 0x1A: _cc |= Fetch8(); return 3;
            case 0x1C: _cc &= Fetch8(); return 3;
            case 0x1D: _a = (_b & 0x80) != 0 ? (byte)0xFF : (byte)0; SetNZ16(D); _cc &= unchecked((byte)~V); return 2;
            case 0x1E: case 0x1F: return Transfer(op);
            case 0x39: _pc = Pull16(ref _s); return 5;
            case 0x3A: _x += _b; return 3;
            case 0x3B: return RestoreInterruptFrame();
            case 0x3C: _cc &= Fetch8(); StackFull(); _cwai = true; return 20;
            case 0x3D: { var product = _a * _b; D = (ushort)product; _cc = (byte)((_cc & ~(Z | C)) | (product == 0 ? Z : 0) | ((product & 0x80) != 0 ? C : 0)); return 11; }
            case 0x3F: SoftwareInterrupt(0xFFFA, true); return 19;
            case 0x10: return Page10(Fetch8());
            case 0x11: return Page11(Fetch8());
            default: return 2;
        }
    }

    private int ArithmeticGroup(byte op)
    {
        var page = op >> 4;
        var low = op & 15;
        if (page < 8) return 2;
        var immediate = page is 8 or 12;
        var direct = page is 9 or 13;
        var indexed = page is 10 or 14;
        var mode = immediate ? 0 : direct ? 1 : indexed ? 2 : 3;
        var accB = page >= 12;
        var reg = accB ? _b : _a;
        var is16 = low is 3 or 12 or 13 or 14 or 15;
        if (is16)
        {
            ushort value;
            if (low == 13 && !accB)
            {
                if (immediate) { var d = (sbyte)Fetch8(); var branchTarget = (ushort)(_pc + d); Push16(ref _s, _pc); _pc = branchTarget; return 7; }
                var subroutineTarget = EffectiveAddress(mode, out var subroutineExtra); Push16(ref _s, _pc); _pc = subroutineTarget; return (mode == 3 ? 8 : 7) + subroutineExtra;
            }
            var extra = 0;
            var ea = immediate ? (ushort)0 : EffectiveAddress(mode, out extra);
            if (low == 15 && accB)
            {
                if (immediate) return 2;
                Write16(ea, _u); SetNZ16(_u); _cc &= unchecked((byte)~V); return (mode == 3 ? 6 : 5) + extra;
            }
            if (low == 15 && !accB)
            {
                if (immediate) return 2;
                Write16(ea, _x); SetNZ16(_x); _cc &= unchecked((byte)~V); return (mode == 3 ? 6 : 5) + extra;
            }
            if (low == 13 && accB)
            {
                if (immediate) return 2;
                Write16(ea, D); SetNZ16(D); _cc &= unchecked((byte)~V); return (mode == 3 ? 6 : 5) + extra;
            }
            value = immediate ? Fetch16() : Read16(ea);
            if (low is 3 && !accB)
            {
                var left = D; var result = (ushort)(left - value); D = result; SetNZ16(result); _cc = (byte)((_cc & ~(V | C)) | (((left ^ value) & (left ^ result) & 0x8000) != 0 ? V : 0) | (left < value ? C : 0));
                return (immediate ? 4 : mode == 3 ? 7 : 6) + extra;
            }
            if (low is 12 && !accB)
            {
                var result = (ushort)(_x - value); SetNZ16(result); _cc = (byte)((_cc & ~(V | C)) | (((_x ^ value) & (_x ^ result) & 0x8000) != 0 ? V : 0) | (_x < value ? C : 0));
                return (immediate ? 4 : mode == 3 ? 7 : 6) + extra;
            }
            if (low == 14 && !accB) { _x = value; SetNZ16(value); _cc &= unchecked((byte)~V); return (immediate ? 3 : mode == 3 ? 6 : 5) + extra; }
            if (low == 12 && accB) { SetNZ16(value); _cc &= unchecked((byte)~V); D = value; return (immediate ? 3 : mode == 3 ? 6 : 5) + extra; }
            if (low == 3 && accB) { var left = D; var wide = left + value; var result = (ushort)wide; D = result; SetNZ16(result); _cc = (byte)((_cc & ~(V | C)) | ((~(left ^ value) & (left ^ result) & 0x8000) != 0 ? V : 0) | (wide > 0xFFFF ? C : 0)); return (immediate ? 4 : mode == 3 ? 7 : 6) + extra; }
            if (low == 14 && accB) { _u = value; SetNZ16(value); _cc &= unchecked((byte)~V); return (immediate ? 3 : mode == 3 ? 6 : 5) + extra; }
            return 2;
        }

        var indexExtra = 0;
        var address = immediate ? (ushort)0 : EffectiveAddress(mode, out indexExtra);
        var cycles = immediate ? 2 : (mode == 3 ? 5 : 4) + indexExtra;
        if (low == 7)
        {
            if (immediate) return 2;
            _bus.Write(address, reg); _cc &= unchecked((byte)~V); SetNZ8(reg); return cycles;
        }
        var value8 = immediate ? Fetch8() : Read8(address);
        switch (low)
        {
            case 0: SetAcc8(accB, Sub8(reg, value8, false)); return cycles;
            case 1: Compare8(reg, value8); return cycles;
            case 2: SetAcc8(accB, Sub8(reg, value8, true)); return cycles;
            case 4: SetAcc8(accB, Logic8((byte)(reg & value8))); return cycles;
            case 5: Logic8((byte)(reg & value8)); return cycles;
            case 6: SetAcc8(accB, value8); _cc &= unchecked((byte)~V); SetNZ8(value8); return cycles;
            case 8: SetAcc8(accB, Logic8((byte)(reg ^ value8))); return cycles;
            case 9: SetAcc8(accB, Add8(reg, value8, (_cc & C) != 0)); return cycles;
            case 10: SetAcc8(accB, Logic8((byte)(reg | value8))); return cycles;
            case 11: SetAcc8(accB, Add8(reg, value8, false)); return cycles;
            case 13: if (immediate) return 2; _pc = address; return 3 + indexExtra;
            default: return 2;
        }
    }

    private int Page10(byte op)
    {
        if (op is >= 0x20 and <= 0x2F) return LongBranch(op & 15);
        if (op == 0x3F) { SoftwareInterrupt(0xFFF4, false); return 20; }
        var page = op >> 4; var low = op & 15;
        if (page < 8) return 2;
        var mode = page is 8 or 12 ? 0 : page is 9 or 13 ? 1 : page is 10 or 14 ? 2 : 3;
        if (low == 3 && page < 12) { Compare16(D, Get16(mode, out _, out var e)); return (mode == 0 ? 5 : mode == 3 ? 8 : 7) + e; }
        if (low == 12 && mode <= 3 && page < 12) { Compare16(_y, Get16(mode, out _, out var e)); return (mode == 0 ? 5 : mode == 3 ? 8 : 7) + e; }
        if (low == 14 && mode <= 3)
        {
            var value = Get16(mode, out _, out var e);
            if (page < 12) _y = value; else { _s = value; _nmiArmed = true; }
            SetNZ16(value); _cc &= unchecked((byte)~V); return (mode == 0 ? 4 : mode == 3 ? 7 : 6) + e;
        }
        if (low == 15 && mode != 0)
        {
            var ea = EffectiveAddress(mode, out var e); var value = page < 12 ? _y : _s;
            Write16(ea, value); SetNZ16(value); _cc &= unchecked((byte)~V); return (mode == 3 ? 7 : 6) + e;
        }
        return 2;
    }

    private int Page11(byte op)
    {
        if (op == 0x3F) { SoftwareInterrupt(0xFFF2, false); return 20; }
        var page = op >> 4; var low = op & 15;
        var mode = page is 8 or 12 ? 0 : page is 9 or 13 ? 1 : page is 10 or 14 ? 2 : 3;
        if (page is < 8 or > 11) return 2;
        int extra;
        if (low == 3) Compare16(_u, Get16(mode, out _, out extra));
        else if (low == 12) Compare16(_s, Get16(mode, out _, out extra));
        else return 2;
        return (mode == 0 ? 5 : mode == 3 ? 8 : 7) + extra;
    }

    private int UnaryAccumulator(byte op)
    {
        var selector = op >> 4;
        var value = selector < 5 ? _a : _b;
        var result = Unary(op & 15, value, out var write);
        if (write) SetAcc8(selector >= 5, result);
        return 2;
    }

    private int UnaryMemory(byte op)
    {
        var mode = op >> 4;
        ushort ea;
        var extra = 0;
        if (mode == 6) ea = EffectiveAddress(2, out extra);
        else ea = Fetch16();
        if ((op & 15) == 14) { _pc = ea; return (mode == 6 ? 3 : 4) + extra; }
        var value = Read8(ea);
        var result = Unary(op & 15, value, out var write);
        if (write) _bus.Write(ea, result);
        return (mode == 6 ? 6 : 7) + extra;
    }

    private int UnaryMemoryDirect(int operation)
    {
        var ea = Direct(); var value = Read8(ea); var result = Unary(operation, value, out var write);
        if (write) _bus.Write(ea, result);
        return operation == 14 ? 3 : 6;
    }

    private byte Unary(int op, byte value, out bool write)
    {
        write = true;
        switch (op)
        {
            case 0: { var r = (byte)-value; _cc = (byte)((_cc & ~(N | Z | V | C)) | (r == 0 ? Z : 0) | ((r & 0x80) != 0 ? N : 0) | (value == 0x80 ? V : 0) | (value != 0 ? C : 0)); return r; }
            case 3: value = (byte)~value; _cc = (byte)((_cc & ~(N | Z | V | C)) | (value == 0 ? Z : 0) | ((value & 0x80) != 0 ? N : 0) | C); return value;
            case 4: { var c = value & 1; value >>= 1; _cc = (byte)((_cc & ~(N | Z | C)) | (value == 0 ? Z : 0) | c); return value; }
            case 6: { var c = value & 1; value = (byte)((value >> 1) | ((_cc & C) << 7)); _cc = (byte)((_cc & ~(N | Z | C)) | (value == 0 ? Z : 0) | ((value & 0x80) != 0 ? N : 0) | c); return value; }
            case 7: { var c = value & 1; value = (byte)((value >> 1) | (value & 0x80)); _cc = (byte)((_cc & ~(N | Z | C)) | (value == 0 ? Z : 0) | ((value & 0x80) != 0 ? N : 0) | c); return value; }
            case 8: { var c = value >> 7; value <<= 1; _cc = (byte)((_cc & ~(N | Z | V | C)) | (value == 0 ? Z : 0) | ((value & 0x80) != 0 ? N : 0) | c | (((value & 0x80) != 0) ^ (c != 0) ? V : 0)); return value; }
            case 9: { var c = value >> 7; value = (byte)((value << 1) | (_cc & C)); _cc = (byte)((_cc & ~(N | Z | V | C)) | (value == 0 ? Z : 0) | ((value & 0x80) != 0 ? N : 0) | c | (((value & 0x80) != 0) ^ (c != 0) ? V : 0)); return value; }
            case 10: value--; SetNZ8(value); _cc = (byte)((_cc & ~V) | (value == 0x7F ? V : 0)); return value;
            case 12: value++; SetNZ8(value); _cc = (byte)((_cc & ~V) | (value == 0x80 ? V : 0)); return value;
            case 13: SetNZ8(value); _cc &= unchecked((byte)~V); write = false; return value;
            case 14: _pc = value; write = false; return value;
            case 15: _cc = (byte)((_cc & ~(N | V | C)) | Z); return 0;
            default: write = false; return value;
        }
    }

    private ushort Direct() => (ushort)(_dp << 8 | Fetch8());
    private ushort EffectiveAddress(int mode, out int extra)
    {
        extra = 0;
        if (mode == 1) return Direct();
        if (mode == 3) return Fetch16();
        if (mode != 2) throw new InvalidOperationException();
        var post = Fetch8();
        var selector = (post >> 5) & 3;
        var index = GetIndex(selector);
        if ((post & 0x80) == 0)
        {
            var offset = (sbyte)(post & 0x1F);
            if ((offset & 0x10) != 0) offset = (sbyte)(offset - 0x20);
            extra = 1;
            return (ushort)(index + offset);
        }
        var indirect = (post & 0x10) != 0;
        ushort ea;
        switch (post & 15)
        {
            case 0: ea = index; index++; extra = 2; break;
            case 1: ea = index; index += 2; extra = 3; break;
            case 2: index--; ea = index; extra = 2; break;
            case 3: index -= 2; ea = index; extra = 3; break;
            case 4: ea = index; break;
            case 5: ea = (ushort)(index + (sbyte)_b); extra = 1; break;
            case 6: ea = (ushort)(index + (sbyte)_a); extra = 1; break;
            case 8: ea = (ushort)(index + (sbyte)Fetch8()); extra = 1; break;
            case 9: ea = (ushort)(index + (short)Fetch16()); extra = 4; break;
            case 11: ea = (ushort)(index + (short)D); extra = 4; break;
            case 12: { var displacement = (sbyte)Fetch8(); ea = (ushort)(_pc + displacement); extra = 1; break; }
            case 13: { var displacement = (short)Fetch16(); ea = (ushort)(_pc + displacement); extra = 5; break; }
            case 15: ea = Fetch16(); extra = 2; break;
            default: ea = index; break;
        }
        SetIndex(selector, index);
        if (indirect) { ea = Read16(ea); extra += 3; }
        return ea;
    }

    private ushort GetIndex(int selector) => selector switch { 0 => _x, 1 => _y, 2 => _u, _ => _s };
    private void SetIndex(int selector, ushort value)
    {
        switch (selector) { case 0: _x = value; break; case 1: _y = value; break; case 2: _u = value; break; default: _s = value; break; }
    }

    private ushort Get16(int mode, out ushort ea, out int extra)
    {
        if (mode == 0) { ea = 0; extra = 0; return Fetch16(); }
        ea = EffectiveAddress(mode, out extra); return Read16(ea);
    }
}
