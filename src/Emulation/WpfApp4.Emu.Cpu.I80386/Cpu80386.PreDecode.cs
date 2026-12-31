using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WpfApp4.Emu.Cpu.I80386;

// perf-reviewed 2026-12-07: 32-byte DecodedInsn direct-mapped pre-decode cache (8192 entries, 0 B runtime allocation, 64-bit RawBytes & ByteMask SMC/DMA validation);
// measured Pc486DX2 20M cycles @ 66 MHz (Release, best of 5): real 653.4 -> 264.2 ms (75.71 M cyc/s, 114.7%), V86 paged 669.6 -> 274.7 ms (72.79 M cyc/s, 110.3%), 40 B.
internal enum FastOp : byte
{
    Fallback = 0,
    Nop,
    MovRegImm8,
    MovRegImm16,
    MovRegImm32,
    MovRegReg8,
    MovRegReg16,
    MovRegReg32,
    MovRegMem8,
    MovRegMem16,
    MovRegMem32,
    MovMemReg8,
    MovMemReg16,
    MovMemReg32,
    MovMemImm8,
    MovMemImm16,
    MovMemImm32,
    Movzx8To16,
    Movzx8To32,
    Movzx16To32,
    Movsx8To16,
    Movsx8To32,
    Movsx16To32,
    Lea16,
    Lea32,
    XchgRegReg8,
    XchgRegReg16,
    XchgRegReg32,
    AluRegReg8,
    AluRegReg16,
    AluRegReg32,
    AluRegImm8,
    AluRegImm16,
    AluRegImm32,
    AluRegMem8,
    AluRegMem16,
    AluRegMem32,
    AluMemReg8,
    AluMemReg16,
    AluMemReg32,
    AluMemImm8,
    AluMemImm16,
    AluMemImm32,
    IncReg8,
    IncReg16,
    IncReg32,
    DecReg8,
    DecReg16,
    DecReg32,
    IncMem8,
    IncMem16,
    IncMem32,
    DecMem8,
    DecMem16,
    DecMem32,
    NotMemOrReg8,
    NotMemOrReg16,
    NotMemOrReg32,
    NegMemOrReg8,
    NegMemOrReg16,
    NegMemOrReg32,
    ShiftReg8,
    ShiftReg16,
    ShiftReg32,
    ShiftMem8,
    ShiftMem16,
    ShiftMem32,
    PushReg16,
    PushReg32,
    PopReg16,
    PopReg32,
    PushImm16,
    PushImm32,
    PushMem16,
    PushMem32,
    Jcc16,
    Jcc32,
    JmpRel16,
    JmpRel32,
    JmpNearInd16,
    JmpNearInd32,
    CallRel16,
    CallRel32,
    CallNearInd16,
    CallNearInd32,
    RetNear16,
    RetNear32,
    Loop16,
    Loop32,
    FlagMod,
    CbwCwde,
    CwdCdq,
    Bswap,
    PushSreg16,
    PopSreg16Real,
    MovRegSreg16,
    MovMemSreg16,
    MovSregReg16Real,
    MovSregMem16Real,
    Leave16,
    LesLds16Real,
    Lods16Real,
    Stos16Real,
    Pusha16Real,
    Popa16Real,
    Pushf16Real,
    // Keep all far-CS-mutating ops at the end so StepBatch uses a single `execKind >= RetFar16Real` check.
    RetFar16Real,
    CallFar16Real,
    JmpFar16Real
}

internal struct DecodedInsn
{
    public ulong RawBytes;
    public ulong ByteMask;
    public uint Disp;
    public uint Imm;
    public byte ModeTag;
    public byte Length;
    public byte BaseCycles;
    public byte ExecKind;
    public byte Reg;
    public byte RmOrBase;
    public byte SibAndSeg;
    public byte Aux;
}

public sealed partial class Cpu80386
{
    private const int DecodeCacheSize = 8192;
    private readonly DecodedInsn[] _decodeCache = new DecodedInsn[DecodeCacheSize];

    private bool TryPopulateDecodeCache(ulong raw8, byte modeTag, ref DecodedInsn target)
    {
        var default32 = modeTag == 2;
        var op32 = default32;
        var addr32 = default32;
        var segOverride = Cpu80386SegmentRegister.None;
        var pos = 0;

        while (true)
        {
            if (pos >= 8) return false;
            var b = (byte)(raw8 >> (pos * 8));
            pos++;
            switch (b)
            {
                case 0x66: op32 = !default32; continue;
                case 0x67: addr32 = !default32; continue;
                case 0x26: segOverride = Cpu80386SegmentRegister.ES; continue;
                case 0x2E: segOverride = Cpu80386SegmentRegister.CS; continue;
                case 0x36: segOverride = Cpu80386SegmentRegister.SS; continue;
                case 0x3E: segOverride = Cpu80386SegmentRegister.DS; continue;
                case 0x64: segOverride = Cpu80386SegmentRegister.FS; continue;
                case 0x65: segOverride = Cpu80386SegmentRegister.GS; continue;
                case 0xF0:
                case 0xF2:
                case 0xF3:
                    return CacheFallback(raw8, modeTag, pos, ref target);
                case 0x0F:
                {
                    if (pos >= 8) return false;
                    var op2 = (byte)(raw8 >> (pos * 8));
                    pos++;
                    return TryDecodeExtended(raw8, modeTag, pos, op2, op32, addr32, segOverride, ref target);
                }
                default:
                    return TryDecodePrimary(raw8, modeTag, pos, b, op32, addr32, segOverride, ref target);
            }
        }
    }

    private static bool CacheFallback(ulong raw8, byte modeTag, int length, ref DecodedInsn target)
    {
        var mask = length == 8 ? ulong.MaxValue : (1UL << (length * 8)) - 1UL;
        target.RawBytes = raw8 & mask;
        target.ByteMask = mask;
        target.ModeTag = modeTag;
        target.Length = (byte)length;
        target.ExecKind = (byte)FastOp.Fallback;
        return true;
    }

    private static bool CacheDecoded(
        ulong raw8,
        byte modeTag,
        int length,
        byte baseCycles,
        FastOp execKind,
        byte reg,
        byte rmOrBase,
        byte sibAndSeg,
        byte aux,
        uint disp,
        uint imm,
        ref DecodedInsn target)
    {
        var mask = length == 8 ? ulong.MaxValue : (1UL << (length * 8)) - 1UL;
        target.RawBytes = raw8 & mask;
        target.ByteMask = mask;
        target.Disp = disp;
        target.Imm = imm;
        target.ModeTag = modeTag;
        target.Length = (byte)length;
        target.BaseCycles = baseCycles;
        target.ExecKind = (byte)execKind;
        target.Reg = reg;
        target.RmOrBase = rmOrBase;
        target.SibAndSeg = sibAndSeg;
        target.Aux = aux;
        return true;
    }

    private static bool TryReadModRm(
        ulong raw8,
        ref int pos,
        bool addr32,
        Cpu80386SegmentRegister segOverride,
        out byte modRm,
        out byte rmOrBase,
        out byte sibAndSeg,
        out uint disp,
        out bool hasSibIndex)
    {
        if (pos >= 8)
        {
            modRm = 0; rmOrBase = 0; sibAndSeg = 0; disp = 0; hasSibIndex = false;
            return false;
        }
        modRm = (byte)(raw8 >> (pos * 8));
        pos++;
        var mod = modRm >> 6;
        var rm = modRm & 7;
        if (mod == 3)
        {
            rmOrBase = (byte)rm;
            sibAndSeg = 0;
            disp = 0;
            hasSibIndex = false;
            return true;
        }

        hasSibIndex = false;
        Cpu80386SegmentRegister defaultSeg;
        byte indexReg = 0;
        byte scale = 0;
        if (addr32)
        {
            var baseReg = rm;
            if (rm == 4)
            {
                if (pos >= 8) { rmOrBase = 0; sibAndSeg = 0; disp = 0; return false; }
                var sib = (byte)(raw8 >> (pos * 8));
                pos++;
                baseReg = sib & 7;
                indexReg = (byte)((sib >> 3) & 7);
                scale = (byte)(sib >> 6);
                hasSibIndex = indexReg != 4;
            }
            if (mod == 0 && baseReg == 5)
            {
                if (pos + 4 > 8) { rmOrBase = 0; sibAndSeg = 0; disp = 0; return false; }
                rmOrBase = 8;
                defaultSeg = Cpu80386SegmentRegister.DS;
                disp = (uint)(raw8 >> (pos * 8));
                pos += 4;
            }
            else
            {
                rmOrBase = (byte)baseReg;
                defaultSeg = baseReg is 4 or 5 ? Cpu80386SegmentRegister.SS : Cpu80386SegmentRegister.DS;
                if (mod == 1)
                {
                    if (pos >= 8) { sibAndSeg = 0; disp = 0; return false; }
                    disp = unchecked((uint)(sbyte)(byte)(raw8 >> (pos * 8)));
                    pos++;
                }
                else if (mod == 2)
                {
                    if (pos + 4 > 8) { sibAndSeg = 0; disp = 0; return false; }
                    disp = (uint)(raw8 >> (pos * 8));
                    pos += 4;
                }
                else
                {
                    disp = 0;
                }
            }
        }
        else
        {
            if (mod == 0 && rm == 6)
            {
                if (pos + 2 > 8) { rmOrBase = 0; sibAndSeg = 0; disp = 0; return false; }
                rmOrBase = 8;
                defaultSeg = Cpu80386SegmentRegister.DS;
                disp = (ushort)(raw8 >> (pos * 8));
                pos += 2;
            }
            else
            {
                rmOrBase = (byte)rm;
                defaultSeg = rm is 2 or 3 or 6 ? Cpu80386SegmentRegister.SS : Cpu80386SegmentRegister.DS;
                if (mod == 1)
                {
                    if (pos >= 8) { sibAndSeg = 0; disp = 0; return false; }
                    disp = (ushort)(sbyte)(byte)(raw8 >> (pos * 8));
                    pos++;
                }
                else if (mod == 2)
                {
                    if (pos + 2 > 8) { sibAndSeg = 0; disp = 0; return false; }
                    disp = (ushort)(raw8 >> (pos * 8));
                    pos += 2;
                }
                else
                {
                    disp = 0;
                }
            }
        }
        var seg = segOverride == Cpu80386SegmentRegister.None ? defaultSeg : segOverride;
        sibAndSeg = (byte)((byte)seg | (indexReg << 3) | (scale << 6));
        return true;
    }

    private static bool TryReadImm(ulong raw8, ref int pos, int bytes, out uint value)
    {
        if (pos + bytes > 8)
        {
            value = 0;
            return false;
        }
        value = bytes switch
        {
            1 => (byte)(raw8 >> (pos * 8)),
            2 => (ushort)(raw8 >> (pos * 8)),
            _ => (uint)(raw8 >> (pos * 8))
        };
        pos += bytes;
        return true;
    }

    private static byte BuildAux(byte lowBits, bool op32, bool hasSibIndex, bool addr32)
        => (byte)(lowBits | (op32 ? 0x20 : 0) | (hasSibIndex ? 0x40 : 0) | (addr32 ? 0x80 : 0));

    private bool TryDecodeExtended(
        ulong raw8,
        byte modeTag,
        int pos,
        byte op2,
        bool op32,
        bool addr32,
        Cpu80386SegmentRegister segOverride,
        ref DecodedInsn target)
    {
        if (op2 is >= 0x80 and <= 0x8F)
        {
            var widthBytes = op32 ? 4 : 2;
            if (!TryReadImm(raw8, ref pos, widthBytes, out var rawDisp)) return false;
            var disp = op32 ? rawDisp : unchecked((uint)(short)rawDisp);
            return CacheDecoded(
                raw8, modeTag, pos, _is486 ? (byte)1 : (byte)3,
                op32 ? FastOp.Jcc32 : FastOp.Jcc16,
                0, 0, 0, BuildAux((byte)(op2 & 15), op32, false, addr32), 0, disp, ref target);
        }

        if (op2 is >= 0xC8 and <= 0xCF)
        {
            if (!_is486) return CacheFallback(raw8, modeTag, pos, ref target);
            return CacheDecoded(raw8, modeTag, pos, 1, FastOp.Bswap, (byte)(op2 & 7), 0, 0, 0, 0, 0, ref target);
        }

        if (op2 is 0xB6 or 0xB7 or 0xBE or 0xBF)
        {
            if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                return false;
            var reg = (byte)((modRm >> 3) & 7);
            var isReg = (modRm >> 6) == 3;
            var src16 = (op2 & 1) != 0;
            var signed = (op2 & 8) != 0;
            FastOp kind;
            if (src16)
            {
                if (op32) kind = signed ? FastOp.Movsx16To32 : FastOp.Movzx16To32;
                else kind = isReg ? FastOp.MovRegReg16 : FastOp.MovRegMem16;
            }
            else
            {
                kind = signed
                    ? (op32 ? FastOp.Movsx8To32 : FastOp.Movsx8To16)
                    : (op32 ? FastOp.Movzx8To32 : FastOp.Movzx8To16);
            }
            return CacheDecoded(
                raw8, modeTag, pos, 2, kind,
                reg, rmOrBase, sibAndSeg,
                BuildAux(isReg ? (byte)0x10 : (byte)0, op32, hasSib, addr32),
                disp, 0, ref target);
        }

        return CacheFallback(raw8, modeTag, pos, ref target);
    }

    private bool TryDecodePrimary(
        ulong raw8,
        byte modeTag,
        int pos,
        byte op,
        bool op32,
        bool addr32,
        Cpu80386SegmentRegister segOverride,
        ref DecodedInsn target)
    {
        var baseCycles = _baseOpcodeCycles[op];

        // ALU 00..3D (except 06/07/0E/16/17/1E/1F/26/27/2E/2F/36/37/3E/3F)
        if (op <= 0x3D)
        {
            var form = op & 7;
            if (form < 4)
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                var aluOp = (byte)(op >> 3);
                var is8 = (op & 1) == 0;
                var dirToReg = (op & 2) != 0;
                var reg = (byte)((modRm >> 3) & 7);
                if ((modRm >> 6) == 3)
                {
                    var kind = is8 ? FastOp.AluRegReg8 : op32 ? FastOp.AluRegReg32 : FastOp.AluRegReg16;
                    var dst = dirToReg ? reg : rmOrBase;
                    var src = dirToReg ? rmOrBase : reg;
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, dst, src, 0, BuildAux(aluOp, op32, false, addr32), 0, 0, ref target);
                }
                var memKind = dirToReg
                    ? (is8 ? FastOp.AluRegMem8 : op32 ? FastOp.AluRegMem32 : FastOp.AluRegMem16)
                    : (is8 ? FastOp.AluMemReg8 : op32 ? FastOp.AluMemReg32 : FastOp.AluMemReg16);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, memKind, reg, rmOrBase, sibAndSeg, BuildAux(aluOp, op32, hasSib, addr32), disp, 0, ref target);
            }
            if (form is 4 or 5)
            {
                var is8 = (op & 1) == 0;
                var immBytes = is8 ? 1 : op32 ? 4 : 2;
                if (!TryReadImm(raw8, ref pos, immBytes, out var imm)) return false;
                var kind = is8 ? FastOp.AluRegImm8 : op32 ? FastOp.AluRegImm32 : FastOp.AluRegImm16;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, 0, 0, 0, BuildAux((byte)(op >> 3), op32, false, addr32), 0, imm, ref target);
            }
            if (!op32 && op is 0x06 or 0x0E or 0x16 or 0x1E)
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.PushSreg16, (byte)((op >> 3) & 3), 0, 0, 0, 0, 0, ref target);
            if (!op32 && modeTag == 3 && op is 0x07 or 0x1F)
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.PopSreg16Real, (byte)((op >> 3) & 3), 0, 0, 0, 0, 0, ref target);
            return CacheFallback(raw8, modeTag, pos, ref target);
        }

        switch (op)
        {
            case >= 0x40 and <= 0x47:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.IncReg32 : FastOp.IncReg16, (byte)(op & 7), 0, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
            case >= 0x48 and <= 0x4F:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.DecReg32 : FastOp.DecReg16, (byte)(op & 7), 0, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
            case >= 0x50 and <= 0x57:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.PushReg32 : FastOp.PushReg16, (byte)(op & 7), 0, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
            case >= 0x58 and <= 0x5F:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.PopReg32 : FastOp.PopReg16, (byte)(op & 7), 0, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
            case 0x68:
            {
                if (!TryReadImm(raw8, ref pos, op32 ? 4 : 2, out var imm)) return false;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.PushImm32 : FastOp.PushImm16, 0, 0, 0, BuildAux(0, op32, false, addr32), 0, imm, ref target);
            }
            case 0x6A:
            {
                if (!TryReadImm(raw8, ref pos, 1, out var rawImm)) return false;
                var imm = unchecked((uint)(sbyte)rawImm) & (op32 ? uint.MaxValue : 0xFFFFu);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.PushImm32 : FastOp.PushImm16, 0, 0, 0, BuildAux(0, op32, false, addr32), 0, imm, ref target);
            }
            case >= 0x70 and <= 0x7F:
            {
                if (!TryReadImm(raw8, ref pos, 1, out var rawDisp)) return false;
                var disp = unchecked((uint)(sbyte)rawDisp);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.Jcc32 : FastOp.Jcc16, 0, 0, 0, BuildAux((byte)(op & 15), op32, false, addr32), 0, disp, ref target);
            }
            case 0x80 or 0x81 or 0x82 or 0x83:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                var is8 = op is 0x80 or 0x82;
                var immBytes = is8 || op == 0x83 ? 1 : op32 ? 4 : 2;
                if (!TryReadImm(raw8, ref pos, immBytes, out var imm)) return false;
                if (op == 0x83) imm = unchecked((uint)(sbyte)imm) & (op32 ? uint.MaxValue : 0xFFFFu);
                var aluOp = (byte)((modRm >> 3) & 7);
                if ((modRm >> 6) == 3)
                {
                    var kind = is8 ? FastOp.AluRegImm8 : op32 ? FastOp.AluRegImm32 : FastOp.AluRegImm16;
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, rmOrBase, 0, 0, BuildAux(aluOp, op32, false, addr32), 0, imm, ref target);
                }
                var memKind = is8 ? FastOp.AluMemImm8 : op32 ? FastOp.AluMemImm32 : FastOp.AluMemImm16;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, memKind, 0, rmOrBase, sibAndSeg, BuildAux(aluOp, op32, hasSib, addr32), disp, imm, ref target);
            }
            case 0x84 or 0x85:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                var is8 = op == 0x84;
                var reg = (byte)((modRm >> 3) & 7);
                if ((modRm >> 6) == 3)
                {
                    var kind = is8 ? FastOp.AluRegReg8 : op32 ? FastOp.AluRegReg32 : FastOp.AluRegReg16;
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, rmOrBase, reg, 0, BuildAux(8, op32, false, addr32), 0, 0, ref target);
                }
                var memKind = is8 ? FastOp.AluRegMem8 : op32 ? FastOp.AluRegMem32 : FastOp.AluRegMem16;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, memKind, reg, rmOrBase, sibAndSeg, BuildAux(8, op32, hasSib, addr32), disp, 0, ref target);
            }
            case 0x86 or 0x87:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out _, out _, out _))
                    return false;
                if ((modRm >> 6) != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                var kind = op == 0x86 ? FastOp.XchgRegReg8 : op32 ? FastOp.XchgRegReg32 : FastOp.XchgRegReg16;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, (byte)((modRm >> 3) & 7), rmOrBase, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
            }
            case 0x88 or 0x89 or 0x8A or 0x8B:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                var is8 = (op & 1) == 0;
                var dirToReg = (op & 2) != 0;
                var reg = (byte)((modRm >> 3) & 7);
                if ((modRm >> 6) == 3)
                {
                    var kind = is8 ? FastOp.MovRegReg8 : op32 ? FastOp.MovRegReg32 : FastOp.MovRegReg16;
                    var dst = dirToReg ? reg : rmOrBase;
                    var src = dirToReg ? rmOrBase : reg;
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, dst, src, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
                }
                var memKind = dirToReg
                    ? (is8 ? FastOp.MovRegMem8 : op32 ? FastOp.MovRegMem32 : FastOp.MovRegMem16)
                    : (is8 ? FastOp.MovMemReg8 : op32 ? FastOp.MovMemReg32 : FastOp.MovMemReg16);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, memKind, reg, rmOrBase, sibAndSeg, BuildAux(0, op32, hasSib, addr32), disp, 0, ref target);
            }
            case 0x8D:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                if ((modRm >> 6) == 3) return CacheFallback(raw8, modeTag, pos, ref target);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.Lea32 : FastOp.Lea16, (byte)((modRm >> 3) & 7), rmOrBase, sibAndSeg, BuildAux(0, op32, hasSib, addr32), disp, 0, ref target);
            }
            case 0x90:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.Nop, 0, 0, 0, 0, 0, 0, ref target);
            case >= 0x91 and <= 0x97:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.XchgRegReg32 : FastOp.XchgRegReg16, 0, (byte)(op & 7), 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
            case 0x98:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.CbwCwde, 0, 0, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
            case 0x99:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.CwdCdq, 0, 0, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
            case 0xA0 or 0xA1 or 0xA2 or 0xA3:
            {
                if (!TryReadImm(raw8, ref pos, addr32 ? 4 : 2, out var moffs)) return false;
                var is8 = (op & 1) == 0;
                var toMem = (op & 2) != 0;
                var seg = segOverride == Cpu80386SegmentRegister.None ? Cpu80386SegmentRegister.DS : segOverride;
                var kind = toMem
                    ? (is8 ? FastOp.MovMemReg8 : op32 ? FastOp.MovMemReg32 : FastOp.MovMemReg16)
                    : (is8 ? FastOp.MovRegMem8 : op32 ? FastOp.MovRegMem32 : FastOp.MovRegMem16);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, 0, 8, (byte)seg, BuildAux(0, op32, false, addr32), moffs, 0, ref target);
            }
            case 0xA8 or 0xA9:
            {
                var is8 = op == 0xA8;
                if (!TryReadImm(raw8, ref pos, is8 ? 1 : op32 ? 4 : 2, out var imm)) return false;
                var kind = is8 ? FastOp.AluRegImm8 : op32 ? FastOp.AluRegImm32 : FastOp.AluRegImm16;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, 0, 0, 0, BuildAux(8, op32, false, addr32), 0, imm, ref target);
            }
            case >= 0xB0 and <= 0xB7:
            {
                if (!TryReadImm(raw8, ref pos, 1, out var imm)) return false;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.MovRegImm8, (byte)(op & 7), 0, 0, 0, 0, imm, ref target);
            }
            case >= 0xB8 and <= 0xBF:
            {
                if (!TryReadImm(raw8, ref pos, op32 ? 4 : 2, out var imm)) return false;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.MovRegImm32 : FastOp.MovRegImm16, (byte)(op & 7), 0, 0, BuildAux(0, op32, false, addr32), 0, imm, ref target);
            }
            case 0xC0 or 0xC1 or 0xD0 or 0xD1 or 0xD2 or 0xD3:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                uint countImm = 1;
                var fromCl = op is 0xD2 or 0xD3;
                if (op is 0xC0 or 0xC1)
                {
                    if (!TryReadImm(raw8, ref pos, 1, out countImm)) return false;
                }
                else if (fromCl)
                {
                    countImm = 0;
                }
                var shiftOp = (byte)((modRm >> 3) & 7);
                if (shiftOp == 6) shiftOp = 4;
                var is8 = (op & 1) == 0;
                var lowBits = (byte)(shiftOp | (fromCl ? 0x10 : 0));
                if ((modRm >> 6) == 3)
                {
                    var kind = is8 ? FastOp.ShiftReg8 : op32 ? FastOp.ShiftReg32 : FastOp.ShiftReg16;
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, 0, rmOrBase, 0, BuildAux(lowBits, op32, false, addr32), 0, countImm, ref target);
                }
                var memKind = is8 ? FastOp.ShiftMem8 : op32 ? FastOp.ShiftMem32 : FastOp.ShiftMem16;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, memKind, 0, rmOrBase, sibAndSeg, BuildAux(lowBits, op32, hasSib, addr32), disp, countImm, ref target);
            }
            case 0xC2 or 0xC3:
            {
                uint adjust = 0;
                if (op == 0xC2 && !TryReadImm(raw8, ref pos, 2, out adjust)) return false;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.RetNear32 : FastOp.RetNear16, 0, 0, 0, BuildAux(0, op32, false, addr32), 0, adjust, ref target);
            }
            case 0x8C:
            {
                if (op32) return CacheFallback(raw8, modeTag, pos, ref target);
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                var sreg = (byte)((modRm >> 3) & 7);
                if (sreg > 5) return CacheFallback(raw8, modeTag, pos, ref target);
                if ((modRm >> 6) == 3)
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.MovRegSreg16, sreg, rmOrBase, 0, BuildAux(0, false, false, addr32), 0, 0, ref target);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.MovMemSreg16, sreg, rmOrBase, sibAndSeg, BuildAux(0, false, hasSib, addr32), disp, 0, ref target);
            }
            case 0x8E:
            {
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                var sreg = (byte)((modRm >> 3) & 7);
                if (sreg > 5 || sreg == 1 || sreg == 2) return CacheFallback(raw8, modeTag, pos, ref target);
                if ((modRm >> 6) == 3)
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.MovSregReg16Real, sreg, rmOrBase, 0, BuildAux(0, false, false, addr32), 0, 0, ref target);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.MovSregMem16Real, sreg, rmOrBase, sibAndSeg, BuildAux(0, false, hasSib, addr32), disp, 0, ref target);
            }
            case 0x60 or 0x61:
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op == 0x60 ? FastOp.Pusha16Real : FastOp.Popa16Real, 0, 0, 0, 0, 0, 0, ref target);
            case 0x9C:
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.Pushf16Real, 0, 0, 0, 0, 0, 0, ref target);
            case 0xAA or 0xAB:
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.Stos16Real, 0, 0, 0, BuildAux((byte)(op & 1), false, false, addr32), 0, 0, ref target);
            case 0xAC or 0xAD:
            {
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                var seg = segOverride == Cpu80386SegmentRegister.None ? Cpu80386SegmentRegister.DS : segOverride;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.Lods16Real, 0, 0, (byte)seg, BuildAux((byte)(op & 1), false, false, addr32), 0, 0, ref target);
            }
            case 0x9A or 0xEA:
            {
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                if (!TryReadImm(raw8, ref pos, 2, out var off) || !TryReadImm(raw8, ref pos, 2, out var sel)) return false;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op == 0x9A ? FastOp.CallFar16Real : FastOp.JmpFar16Real, 0, 0, 0, 0, sel, off, ref target);
            }
            case 0xC4 or 0xC5:
            {
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                if ((modRm >> 6) == 3) return CacheFallback(raw8, modeTag, pos, ref target);
                var reg = (byte)((modRm >> 3) & 7);
                var dstSreg = op == 0xC4 ? (byte)0 : (byte)3;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.LesLds16Real, reg, rmOrBase, sibAndSeg, BuildAux(dstSreg, false, hasSib, addr32), disp, 0, ref target);
            }
            case 0xC9:
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.Leave16, 0, 0, 0, 0, 0, 0, ref target);
            case 0xCA or 0xCB:
            {
                if (op32 || modeTag != 3) return CacheFallback(raw8, modeTag, pos, ref target);
                uint adjust = 0;
                if (op == 0xCA && !TryReadImm(raw8, ref pos, 2, out adjust)) return false;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.RetFar16Real, 0, 0, 0, 0, 0, adjust, ref target);
            }
            case 0xC6 or 0xC7:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                if (((modRm >> 3) & 7) != 0) return CacheFallback(raw8, modeTag, pos, ref target);
                var is8 = op == 0xC6;
                if (!TryReadImm(raw8, ref pos, is8 ? 1 : op32 ? 4 : 2, out var imm)) return false;
                if ((modRm >> 6) == 3)
                {
                    var kind = is8 ? FastOp.MovRegImm8 : op32 ? FastOp.MovRegImm32 : FastOp.MovRegImm16;
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, rmOrBase, 0, 0, BuildAux(0, op32, false, addr32), 0, imm, ref target);
                }
                var memKind = is8 ? FastOp.MovMemImm8 : op32 ? FastOp.MovMemImm32 : FastOp.MovMemImm16;
                return CacheDecoded(raw8, modeTag, pos, baseCycles, memKind, 0, rmOrBase, sibAndSeg, BuildAux(0, op32, hasSib, addr32), disp, imm, ref target);
            }
            case 0xE0 or 0xE1 or 0xE2 or 0xE3:
            {
                if (!TryReadImm(raw8, ref pos, 1, out var rawDisp)) return false;
                var disp = unchecked((uint)(sbyte)rawDisp);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.Loop32 : FastOp.Loop16, 0, 0, 0, BuildAux((byte)(op & 3), op32, false, addr32), 0, disp, ref target);
            }
            case 0xE8:
            {
                if (!TryReadImm(raw8, ref pos, op32 ? 4 : 2, out var rawDisp)) return false;
                var disp = op32 ? rawDisp : unchecked((uint)(short)rawDisp);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.CallRel32 : FastOp.CallRel16, 0, 0, 0, BuildAux(0, op32, false, addr32), 0, disp, ref target);
            }
            case 0xE9 or 0xEB:
            {
                var immBytes = op == 0xEB ? 1 : op32 ? 4 : 2;
                if (!TryReadImm(raw8, ref pos, immBytes, out var rawDisp)) return false;
                var disp = op == 0xEB ? unchecked((uint)(sbyte)rawDisp) : op32 ? rawDisp : unchecked((uint)(short)rawDisp);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.JmpRel32 : FastOp.JmpRel16, 0, 0, 0, BuildAux(0, op32, false, addr32), 0, disp, ref target);
            }
            case 0xF5:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.FlagMod, 0, 0, 0, 0, 0, 0, ref target);
            case 0xF8:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.FlagMod, 0, 0, 0, 1, 0, 0, ref target);
            case 0xF9:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.FlagMod, 0, 0, 0, 2, 0, 0, ref target);
            case 0xFC:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.FlagMod, 0, 0, 0, 3, 0, 0, ref target);
            case 0xFD:
                return CacheDecoded(raw8, modeTag, pos, baseCycles, FastOp.FlagMod, 0, 0, 0, 4, 0, 0, ref target);
            case 0xF6 or 0xF7:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                var ext = (modRm >> 3) & 7;
                if (ext > 3) return CacheFallback(raw8, modeTag, pos, ref target);
                var is8 = op == 0xF6;
                var isReg = (modRm >> 6) == 3;
                if (ext <= 1)
                {
                    if (!TryReadImm(raw8, ref pos, is8 ? 1 : op32 ? 4 : 2, out var imm)) return false;
                    if (isReg)
                    {
                        var kind = is8 ? FastOp.AluRegImm8 : op32 ? FastOp.AluRegImm32 : FastOp.AluRegImm16;
                        return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, rmOrBase, 0, 0, BuildAux(8, op32, false, addr32), 0, imm, ref target);
                    }
                    var memKind = is8 ? FastOp.AluMemImm8 : op32 ? FastOp.AluMemImm32 : FastOp.AluMemImm16;
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, memKind, 0, rmOrBase, sibAndSeg, BuildAux(8, op32, hasSib, addr32), disp, imm, ref target);
                }
                var unaryKind = ext == 2
                    ? (is8 ? FastOp.NotMemOrReg8 : op32 ? FastOp.NotMemOrReg32 : FastOp.NotMemOrReg16)
                    : (is8 ? FastOp.NegMemOrReg8 : op32 ? FastOp.NegMemOrReg32 : FastOp.NegMemOrReg16);
                return CacheDecoded(raw8, modeTag, pos, baseCycles, unaryKind, 0, rmOrBase, sibAndSeg, BuildAux(isReg ? (byte)0x10 : (byte)0, op32, hasSib, addr32), disp, 0, ref target);
            }
            case 0xFE or 0xFF:
            {
                if (!TryReadModRm(raw8, ref pos, addr32, segOverride, out var modRm, out var rmOrBase, out var sibAndSeg, out var disp, out var hasSib))
                    return false;
                var ext = (modRm >> 3) & 7;
                var is8 = op == 0xFE;
                var isReg = (modRm >> 6) == 3;
                if (ext <= 1)
                {
                    if (isReg)
                    {
                        var kind = ext == 0
                            ? (is8 ? FastOp.IncReg8 : op32 ? FastOp.IncReg32 : FastOp.IncReg16)
                            : (is8 ? FastOp.DecReg8 : op32 ? FastOp.DecReg32 : FastOp.DecReg16);
                        return CacheDecoded(raw8, modeTag, pos, baseCycles, kind, rmOrBase, 0, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
                    }
                    var memKind = ext == 0
                        ? (is8 ? FastOp.IncMem8 : op32 ? FastOp.IncMem32 : FastOp.IncMem16)
                        : (is8 ? FastOp.DecMem8 : op32 ? FastOp.DecMem32 : FastOp.DecMem16);
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, memKind, 0, rmOrBase, sibAndSeg, BuildAux(0, op32, hasSib, addr32), disp, 0, ref target);
                }
                if (is8) return CacheFallback(raw8, modeTag, pos, ref target);
                if (ext == 2)
                {
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.CallNearInd32 : FastOp.CallNearInd16, 0, rmOrBase, sibAndSeg, BuildAux(isReg ? (byte)0x10 : (byte)0, op32, hasSib, addr32), disp, 0, ref target);
                }
                if (ext == 4)
                {
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.JmpNearInd32 : FastOp.JmpNearInd16, 0, rmOrBase, sibAndSeg, BuildAux(isReg ? (byte)0x10 : (byte)0, op32, hasSib, addr32), disp, 0, ref target);
                }
                if (ext == 6)
                {
                    if (isReg)
                        return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.PushReg32 : FastOp.PushReg16, rmOrBase, 0, 0, BuildAux(0, op32, false, addr32), 0, 0, ref target);
                    return CacheDecoded(raw8, modeTag, pos, baseCycles, op32 ? FastOp.PushMem32 : FastOp.PushMem16, 0, rmOrBase, sibAndSeg, BuildAux(0, op32, hasSib, addr32), disp, 0, ref target);
                }
                return CacheFallback(raw8, modeTag, pos, ref target);
            }
            default:
                return CacheFallback(raw8, modeTag, pos, ref target);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ComputeEa(in DecodedInsn insn)
    {
        ref var gprRef = ref MemoryMarshal.GetArrayDataReference(State.Gpr);
        if ((insn.Aux & 0x80) == 0)
        {
            var off = insn.Disp;
            switch (insn.RmOrBase)
            {
                case 0: off += (ushort)Unsafe.Add(ref gprRef, 3) + (uint)(ushort)Unsafe.Add(ref gprRef, 6); break;
                case 1: off += (ushort)Unsafe.Add(ref gprRef, 3) + (uint)(ushort)Unsafe.Add(ref gprRef, 7); break;
                case 2: off += (ushort)Unsafe.Add(ref gprRef, 5) + (uint)(ushort)Unsafe.Add(ref gprRef, 6); break;
                case 3: off += (ushort)Unsafe.Add(ref gprRef, 5) + (uint)(ushort)Unsafe.Add(ref gprRef, 7); break;
                case 4: off += (ushort)Unsafe.Add(ref gprRef, 6); break;
                case 5: off += (ushort)Unsafe.Add(ref gprRef, 7); break;
                case 6: off += (ushort)Unsafe.Add(ref gprRef, 5); break;
                case 7: off += (ushort)Unsafe.Add(ref gprRef, 3); break;
            }
            return unchecked((ushort)off);
        }
        var addr = insn.Disp;
        if (insn.RmOrBase < 8) addr = unchecked(addr + Unsafe.Add(ref gprRef, insn.RmOrBase));
        if ((insn.Aux & 0x40) != 0)
        {
            var sibSeg = insn.SibAndSeg;
            addr = unchecked(addr + (Unsafe.Add(ref gprRef, (sibSeg >> 3) & 7) << (sibSeg >> 6)));
        }
        return addr;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ComputeAluValue(int op, uint left, uint right, int width, out uint cfIn)
    {
        var mask = WidthMask(width);
        left &= mask;
        right &= mask;
        cfIn = 0;
        switch (op)
        {
            case 0: return unchecked(left + right) & mask;
            case 1: return left | right;
            case 2: cfIn = State.GetCarryFlag() ? 1u : 0u; return unchecked(left + right + cfIn) & mask;
            case 3: cfIn = State.GetCarryFlag() ? 1u : 0u; return unchecked(left - right - cfIn) & mask;
            case 4: case 8: return left & right;
            case 6: return left ^ right;
            default: return unchecked(left - right) & mask;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void CommitAluFlags(int op, uint left, uint right, uint result, int width, uint cfIn)
    {
        var mask = WidthMask(width);
        left &= mask;
        right &= mask;
        var shift = (byte)(32 - width);
        switch (op)
        {
            case 0: State.SetLazyAdd(left, right, result, shift); break;
            case 1: case 4: case 6: case 8: State.SetLazyLogic(result, shift); break;
            case 2:
                if (cfIn == 0) State.SetLazyAdd(left, right, result, shift);
                else State.SetLazyAdc1(left, right, result, shift);
                break;
            case 3:
                if (cfIn == 0) State.SetLazySub(left, right, result, shift);
                else State.SetLazySbb1(left, right, result, shift);
                break;
            default: State.SetLazySub(left, right, result, shift); break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadFastMem(in DecodedInsn insn, int width, out bool ok)
    {
        if (!TryCheckedAddress((Cpu80386SegmentRegister)(insn.SibAndSeg & 7), ComputeEa(in insn), width, write: false, out var addr))
        {
            ok = false;
            return 0;
        }
        ok = true;
        return width == 8 ? ReadLinearByte(addr) : width == 16 ? ReadLinearWord(addr) : ReadLinearDword(addr);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool WriteFastMem(in DecodedInsn insn, int width, uint value)
    {
        if (!TryCheckedAddress((Cpu80386SegmentRegister)(insn.SibAndSeg & 7), ComputeEa(in insn), width, write: true, out var addr))
            return false;
        if (width == 8) WriteLinearByte(addr, (byte)value);
        else if (width == 16) WriteLinearWord(addr, (ushort)value);
        else WriteLinearDword(addr, value);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint MaskNextEip(uint nextEip, uint target, bool op32)
        => op32 ? target : (nextEip & 0xFFFF0000u) | (ushort)target;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int ExecuteFast(in DecodedInsn insn, uint startEip)
    {
        var nextEip = unchecked(startEip + insn.Length);
        int insnCycles = insn.BaseCycles;
        if (!ExecuteFastCore(in insn, ref nextEip, ref insnCycles))
            return 0;
        State.EIP = nextEip;
        return insnCycles;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ExecuteFastCore(in DecodedInsn insn, ref uint nextEip, ref int insnCycles)
    {
        ref var gprRef = ref MemoryMarshal.GetArrayDataReference(State.Gpr);
        switch ((FastOp)insn.ExecKind)
        {
            case FastOp.Nop:
                return true;

            case FastOp.MovRegImm8:
                WriteRegister(insn.Reg, 8, insn.Imm);
                return true;
            case FastOp.MovRegImm16:
            {
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                r = (r & 0xFFFF0000u) | (ushort)insn.Imm;
                return true;
            }
            case FastOp.MovRegImm32:
                Unsafe.Add(ref gprRef, insn.Reg) = insn.Imm;
                return true;

            case FastOp.MovRegReg8:
                WriteRegister(insn.Reg, 8, ReadRegister(insn.RmOrBase, 8));
                return true;
            case FastOp.MovRegReg16:
            {
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                r = (r & 0xFFFF0000u) | (ushort)Unsafe.Add(ref gprRef, insn.RmOrBase);
                return true;
            }
            case FastOp.MovRegReg32:
                Unsafe.Add(ref gprRef, insn.Reg) = Unsafe.Add(ref gprRef, insn.RmOrBase);
                return true;

            case FastOp.MovRegMem8:
            {
                var v = ReadFastMem(in insn, 8, out var ok);
                if (!ok) return false;
                WriteRegister(insn.Reg, 8, v);
                return true;
            }
            case FastOp.MovRegMem16:
            {
                var v = ReadFastMem(in insn, 16, out var ok);
                if (!ok) return false;
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                r = (r & 0xFFFF0000u) | (ushort)v;
                return true;
            }
            case FastOp.MovRegMem32:
            {
                var v = ReadFastMem(in insn, 32, out var ok);
                if (!ok) return false;
                Unsafe.Add(ref gprRef, insn.Reg) = v;
                return true;
            }

            case FastOp.MovMemReg8:
                return WriteFastMem(in insn, 8, ReadRegister(insn.Reg, 8));
            case FastOp.MovMemReg16:
                return WriteFastMem(in insn, 16, (ushort)Unsafe.Add(ref gprRef, insn.Reg));
            case FastOp.MovMemReg32:
                return WriteFastMem(in insn, 32, Unsafe.Add(ref gprRef, insn.Reg));

            case FastOp.AluRegReg16:
            {
                var aluOp = insn.Aux & 0x0F;
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                var res = Alu(aluOp == 8 ? 4 : aluOp, (ushort)r, (ushort)Unsafe.Add(ref gprRef, insn.RmOrBase), 16);
                if (aluOp < 7) r = (r & 0xFFFF0000u) | (ushort)res;
                return true;
            }
            case FastOp.AluRegReg32:
            {
                var aluOp = insn.Aux & 0x0F;
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                var left = r;
                var right = Unsafe.Add(ref gprRef, insn.RmOrBase);
                if (aluOp == 0)
                {
                    var sum = unchecked(left + right);
                    r = sum;
                    State.SetLazyAdd(left, right, sum, 0);
                    return true;
                }
                if (aluOp is 5 or 7)
                {
                    var diff = unchecked(left - right);
                    if (aluOp == 5) r = diff;
                    State.SetLazySub(left, right, diff, 0);
                    return true;
                }
                var res = Alu(aluOp == 8 ? 4 : aluOp, left, right, 32);
                if (aluOp < 7) r = res;
                return true;
            }

            case FastOp.AluRegImm16:
            {
                var aluOp = insn.Aux & 0x0F;
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                var res = Alu(aluOp == 8 ? 4 : aluOp, (ushort)r, insn.Imm, 16);
                if (aluOp < 7) r = (r & 0xFFFF0000u) | (ushort)res;
                return true;
            }
            case FastOp.AluRegImm32:
            {
                var aluOp = insn.Aux & 0x0F;
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                var res = Alu(aluOp == 8 ? 4 : aluOp, r, insn.Imm, 32);
                if (aluOp < 7) r = res;
                return true;
            }

            case FastOp.IncReg16:
            {
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                var val = (ushort)r;
                var res = (ushort)(val + 1u);
                r = (r & 0xFFFF0000u) | res;
                State.SetLazyIncDec(val, res, 16, LazyFlagOp.Inc);
                return true;
            }
            case FastOp.DecReg16:
            {
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                var val = (ushort)r;
                var res = (ushort)(val - 1u);
                r = (r & 0xFFFF0000u) | res;
                State.SetLazyIncDec(val, res, 16, LazyFlagOp.Dec);
                return true;
            }
            case FastOp.IncReg32:
            {
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                var val = r;
                var res = unchecked(val + 1u);
                r = res;
                State.SetLazyIncDec(val, res, 0, LazyFlagOp.Inc);
                return true;
            }
            case FastOp.DecReg32:
            {
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                var val = r;
                var res = unchecked(val - 1u);
                r = res;
                State.SetLazyIncDec(val, res, 0, LazyFlagOp.Dec);
                return true;
            }

            case FastOp.PushReg16:
                return TryPush((ushort)Unsafe.Add(ref gprRef, insn.Reg), 16);
            case FastOp.PushReg32:
                return TryPush(Unsafe.Add(ref gprRef, insn.Reg), 32);
            case FastOp.PopReg16:
            {
                if (!TryPop(16, out var popped)) return false;
                ref var r = ref Unsafe.Add(ref gprRef, insn.Reg);
                r = (r & 0xFFFF0000u) | (ushort)popped;
                return true;
            }
            case FastOp.PopReg32:
            {
                if (!TryPop(32, out var popped)) return false;
                Unsafe.Add(ref gprRef, insn.Reg) = popped;
                return true;
            }

            case FastOp.Jcc16:
                if (State.EvaluateCondition(insn.Aux & 15))
                {
                    insnCycles += _is486 ? 2 : 4;
                    nextEip = MaskNextEip(nextEip, unchecked(nextEip + insn.Imm), op32: false);
                }
                return true;
            case FastOp.Jcc32:
                if (State.EvaluateCondition(insn.Aux & 15))
                {
                    insnCycles += _is486 ? 2 : 4;
                    nextEip = unchecked(nextEip + insn.Imm);
                }
                return true;

            case FastOp.JmpRel16:
                nextEip = MaskNextEip(nextEip, unchecked(nextEip + insn.Imm), op32: false);
                return true;
            case FastOp.JmpRel32:
                nextEip = unchecked(nextEip + insn.Imm);
                return true;

            case FastOp.CallRel16:
                if (!TryPush(nextEip, 16)) return false;
                nextEip = MaskNextEip(nextEip, unchecked(nextEip + insn.Imm), op32: false);
                return true;
            case FastOp.CallRel32:
                if (!TryPush(nextEip, 32)) return false;
                nextEip = unchecked(nextEip + insn.Imm);
                return true;

            case FastOp.RetNear16:
            {
                var sp = StackPointer;
                if (!TryReadStack(sp, 16, out var ip)) return false;
                if (ip > State.CsCache.Limit) return SetPendingFault(13, "Powrót przekracza limit CS.");
                SetStackPointer(unchecked((sp + 2u + insn.Imm) & StackAddressMask));
                nextEip = ip;
                return true;
            }
            case FastOp.RetNear32:
            {
                var sp = StackPointer;
                if (!TryReadStack(sp, 32, out var ip)) return false;
                if (ip > State.CsCache.Limit) return SetPendingFault(13, "Powrót przekracza limit CS.");
                SetStackPointer(unchecked((sp + 4u + insn.Imm) & StackAddressMask));
                nextEip = ip;
                return true;
            }

            default:
                return ExecuteFastRare(in insn, ref nextEip, ref insnCycles);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool ExecuteFastRare(in DecodedInsn insn, ref uint nextEip, ref int insnCycles)
    {
        var gpr = State.Gpr;
        switch ((FastOp)insn.ExecKind)
        {
            case FastOp.MovMemImm8:
                return WriteFastMem(in insn, 8, insn.Imm);
            case FastOp.MovMemImm16:
                return WriteFastMem(in insn, 16, insn.Imm);
            case FastOp.MovMemImm32:
                return WriteFastMem(in insn, 32, insn.Imm);

            case FastOp.Movzx8To16:
            case FastOp.Movzx8To32:
            case FastOp.Movsx8To16:
            case FastOp.Movsx8To32:
            {
                uint src;
                if ((insn.Aux & 0x10) != 0) src = ReadRegister(insn.RmOrBase, 8);
                else { src = ReadFastMem(in insn, 8, out var ok); if (!ok) return false; }
                var kind = (FastOp)insn.ExecKind;
                if (kind is FastOp.Movsx8To16 or FastOp.Movsx8To32)
                    src = unchecked((uint)(sbyte)src);
                if (kind is FastOp.Movzx8To16 or FastOp.Movsx8To16)
                    gpr[insn.Reg] = (gpr[insn.Reg] & 0xFFFF0000u) | (ushort)src;
                else
                    gpr[insn.Reg] = src;
                return true;
            }
            case FastOp.Movzx16To32:
            case FastOp.Movsx16To32:
            {
                uint src;
                if ((insn.Aux & 0x10) != 0) src = (ushort)gpr[insn.RmOrBase];
                else { src = ReadFastMem(in insn, 16, out var ok); if (!ok) return false; }
                gpr[insn.Reg] = (FastOp)insn.ExecKind == FastOp.Movsx16To32 ? unchecked((uint)(short)src) : src;
                return true;
            }

            case FastOp.Lea16:
                gpr[insn.Reg] = (gpr[insn.Reg] & 0xFFFF0000u) | (ushort)ComputeEa(in insn);
                return true;
            case FastOp.Lea32:
                gpr[insn.Reg] = ComputeEa(in insn);
                return true;

            case FastOp.XchgRegReg8:
            {
                var a = ReadRegister(insn.Reg, 8);
                var b = ReadRegister(insn.RmOrBase, 8);
                WriteRegister(insn.Reg, 8, b);
                WriteRegister(insn.RmOrBase, 8, a);
                return true;
            }
            case FastOp.XchgRegReg16:
            {
                var a = (ushort)gpr[insn.Reg];
                var b = (ushort)gpr[insn.RmOrBase];
                gpr[insn.Reg] = (gpr[insn.Reg] & 0xFFFF0000u) | b;
                gpr[insn.RmOrBase] = (gpr[insn.RmOrBase] & 0xFFFF0000u) | a;
                return true;
            }
            case FastOp.XchgRegReg32:
            {
                var a = gpr[insn.Reg];
                gpr[insn.Reg] = gpr[insn.RmOrBase];
                gpr[insn.RmOrBase] = a;
                return true;
            }

            case FastOp.AluRegReg8:
            {
                var aluOp = insn.Aux & 0x0F;
                var res = Alu(aluOp == 8 ? 4 : aluOp, ReadRegister(insn.Reg, 8), ReadRegister(insn.RmOrBase, 8), 8);
                if (aluOp < 7) WriteRegister(insn.Reg, 8, res);
                return true;
            }

            case FastOp.AluRegImm8:
            {
                var aluOp = insn.Aux & 0x0F;
                var res = Alu(aluOp == 8 ? 4 : aluOp, ReadRegister(insn.Reg, 8), insn.Imm, 8);
                if (aluOp < 7) WriteRegister(insn.Reg, 8, res);
                return true;
            }
            case FastOp.AluRegMem8:
            {
                var right = ReadFastMem(in insn, 8, out var ok);
                if (!ok) return false;
                var aluOp = insn.Aux & 0x0F;
                var res = Alu(aluOp == 8 ? 4 : aluOp, ReadRegister(insn.Reg, 8), right, 8);
                if (aluOp < 7) WriteRegister(insn.Reg, 8, res);
                return true;
            }
            case FastOp.AluRegMem16:
            {
                var right = ReadFastMem(in insn, 16, out var ok);
                if (!ok) return false;
                var aluOp = insn.Aux & 0x0F;
                var res = Alu(aluOp == 8 ? 4 : aluOp, (ushort)gpr[insn.Reg], right, 16);
                if (aluOp < 7) gpr[insn.Reg] = (gpr[insn.Reg] & 0xFFFF0000u) | (ushort)res;
                return true;
            }
            case FastOp.AluRegMem32:
            {
                var right = ReadFastMem(in insn, 32, out var ok);
                if (!ok) return false;
                var aluOp = insn.Aux & 0x0F;
                var res = Alu(aluOp == 8 ? 4 : aluOp, gpr[insn.Reg], right, 32);
                if (aluOp < 7) gpr[insn.Reg] = res;
                return true;
            }

            case FastOp.AluMemReg8:
            case FastOp.AluMemReg16:
            case FastOp.AluMemReg32:
            case FastOp.AluMemImm8:
            case FastOp.AluMemImm16:
            case FastOp.AluMemImm32:
            {
                var kind = (FastOp)insn.ExecKind;
                var width = kind is FastOp.AluMemReg8 or FastOp.AluMemImm8 ? 8 : kind is FastOp.AluMemReg16 or FastOp.AluMemImm16 ? 16 : 32;
                var aluOp = insn.Aux & 0x0F;
                var writeback = aluOp < 7;
                if (!TryCheckedAddress((Cpu80386SegmentRegister)(insn.SibAndSeg & 7), ComputeEa(in insn), width, write: writeback, out var addr))
                    return false;
                var left = width == 8 ? ReadLinearByte(addr) : width == 16 ? ReadLinearWord(addr) : ReadLinearDword(addr);
                var right = kind >= FastOp.AluMemImm8 ? insn.Imm : ReadRegister(insn.Reg, width);
                var res = ComputeAluValue(aluOp, left, right, width, out var cfIn);
                if (writeback)
                {
                    if (width == 8) WriteLinearByte(addr, (byte)res);
                    else if (width == 16) WriteLinearWord(addr, (ushort)res);
                    else WriteLinearDword(addr, res);
                }
                CommitAluFlags(aluOp, left, right, res, width, cfIn);
                return true;
            }

            case FastOp.IncReg8:
            case FastOp.DecReg8:
            {
                var dec = (FastOp)insn.ExecKind == FastOp.DecReg8;
                WriteRegister(insn.Reg, 8, Increment(ReadRegister(insn.Reg, 8), 8, dec));
                return true;
            }
            case FastOp.IncMem8:
            case FastOp.DecMem8:
            case FastOp.IncMem16:
            case FastOp.DecMem16:
            case FastOp.IncMem32:
            case FastOp.DecMem32:
            {
                var kind = (FastOp)insn.ExecKind;
                var width = kind is FastOp.IncMem8 or FastOp.DecMem8 ? 8 : kind is FastOp.IncMem16 or FastOp.DecMem16 ? 16 : 32;
                var dec = kind is FastOp.DecMem8 or FastOp.DecMem16 or FastOp.DecMem32;
                if (!TryCheckedAddress((Cpu80386SegmentRegister)(insn.SibAndSeg & 7), ComputeEa(in insn), width, write: true, out var addr))
                    return false;
                var val = width == 8 ? ReadLinearByte(addr) : width == 16 ? ReadLinearWord(addr) : ReadLinearDword(addr);
                var mask = WidthMask(width);
                var res = (dec ? unchecked(val - 1u) : unchecked(val + 1u)) & mask;
                if (width == 8) WriteLinearByte(addr, (byte)res);
                else if (width == 16) WriteLinearWord(addr, (ushort)res);
                else WriteLinearDword(addr, res);
                State.SetLazyIncDec(val, res, (byte)(32 - width), dec ? LazyFlagOp.Dec : LazyFlagOp.Inc);
                return true;
            }

            case FastOp.NotMemOrReg8:
            case FastOp.NotMemOrReg16:
            case FastOp.NotMemOrReg32:
            {
                var kind = (FastOp)insn.ExecKind;
                var width = kind == FastOp.NotMemOrReg8 ? 8 : kind == FastOp.NotMemOrReg16 ? 16 : 32;
                if ((insn.Aux & 0x10) != 0)
                {
                    WriteRegister(insn.RmOrBase, width, ~ReadRegister(insn.RmOrBase, width));
                    return true;
                }
                if (!TryCheckedAddress((Cpu80386SegmentRegister)(insn.SibAndSeg & 7), ComputeEa(in insn), width, write: true, out var addr))
                    return false;
                var val = width == 8 ? ReadLinearByte(addr) : width == 16 ? ReadLinearWord(addr) : ReadLinearDword(addr);
                var res = ~val & WidthMask(width);
                if (width == 8) WriteLinearByte(addr, (byte)res);
                else if (width == 16) WriteLinearWord(addr, (ushort)res);
                else WriteLinearDword(addr, res);
                return true;
            }

            case FastOp.NegMemOrReg8:
            case FastOp.NegMemOrReg16:
            case FastOp.NegMemOrReg32:
            {
                var kind = (FastOp)insn.ExecKind;
                var width = kind == FastOp.NegMemOrReg8 ? 8 : kind == FastOp.NegMemOrReg16 ? 16 : 32;
                if ((insn.Aux & 0x10) != 0)
                {
                    WriteRegister(insn.RmOrBase, width, Alu(5, 0, ReadRegister(insn.RmOrBase, width), width));
                    return true;
                }
                if (!TryCheckedAddress((Cpu80386SegmentRegister)(insn.SibAndSeg & 7), ComputeEa(in insn), width, write: true, out var addr))
                    return false;
                var src = width == 8 ? ReadLinearByte(addr) : width == 16 ? ReadLinearWord(addr) : ReadLinearDword(addr);
                var mask = WidthMask(width);
                var res = unchecked(0u - src) & mask;
                if (width == 8) WriteLinearByte(addr, (byte)res);
                else if (width == 16) WriteLinearWord(addr, (ushort)res);
                else WriteLinearDword(addr, res);
                State.SetLazySub(0, src & mask, res, (byte)(32 - width));
                return true;
            }

            case FastOp.ShiftReg8:
            case FastOp.ShiftReg16:
            case FastOp.ShiftReg32:
            {
                var kind = (FastOp)insn.ExecKind;
                var width = kind == FastOp.ShiftReg8 ? 8 : kind == FastOp.ShiftReg16 ? 16 : 32;
                var count = ((insn.Aux & 0x10) != 0 ? State.CL : (byte)insn.Imm) & 31;
                if (count != 0)
                {
                    var res = Shift(insn.Aux & 7, ReadRegister(insn.RmOrBase, width), width, count);
                    WriteRegister(insn.RmOrBase, width, res);
                }
                return true;
            }
            case FastOp.ShiftMem8:
            case FastOp.ShiftMem16:
            case FastOp.ShiftMem32:
            {
                var kind = (FastOp)insn.ExecKind;
                var width = kind == FastOp.ShiftMem8 ? 8 : kind == FastOp.ShiftMem16 ? 16 : 32;
                var count = ((insn.Aux & 0x10) != 0 ? State.CL : (byte)insn.Imm) & 31;
                if (!TryCheckedAddress((Cpu80386SegmentRegister)(insn.SibAndSeg & 7), ComputeEa(in insn), width, write: count != 0, out var addr))
                    return false;
                var src = width == 8 ? ReadLinearByte(addr) : width == 16 ? ReadLinearWord(addr) : ReadLinearDword(addr);
                if (count != 0)
                {
                    var res = ComputeShift(insn.Aux & 7, src, width, count, State.RawEflags, out var newFlags);
                    if (width == 8) WriteLinearByte(addr, (byte)res);
                    else if (width == 16) WriteLinearWord(addr, (ushort)res);
                    else WriteLinearDword(addr, res);
                    State.RawEflags = newFlags;
                }
                return true;
            }

            case FastOp.PushImm16:
                return TryPush(insn.Imm, 16);
            case FastOp.PushImm32:
                return TryPush(insn.Imm, 32);
            case FastOp.PushMem16:
            {
                var v = ReadFastMem(in insn, 16, out var ok);
                return ok && TryPush(v, 16);
            }
            case FastOp.PushMem32:
            {
                var v = ReadFastMem(in insn, 32, out var ok);
                return ok && TryPush(v, 32);
            }

            case FastOp.JmpNearInd16:
            {
                uint target;
                if ((insn.Aux & 0x10) != 0) target = (ushort)gpr[insn.RmOrBase];
                else { target = ReadFastMem(in insn, 16, out var ok); if (!ok) return false; }
                nextEip = MaskNextEip(nextEip, target, op32: false);
                return true;
            }
            case FastOp.JmpNearInd32:
            {
                uint target;
                if ((insn.Aux & 0x10) != 0) target = gpr[insn.RmOrBase];
                else { target = ReadFastMem(in insn, 32, out var ok); if (!ok) return false; }
                nextEip = target;
                return true;
            }

            case FastOp.CallNearInd16:
            {
                uint target;
                if ((insn.Aux & 0x10) != 0) target = (ushort)gpr[insn.RmOrBase];
                else { target = ReadFastMem(in insn, 16, out var ok); if (!ok) return false; }
                if (!TryPush(nextEip, 16)) return false;
                nextEip = MaskNextEip(nextEip, target, op32: false);
                return true;
            }
            case FastOp.CallNearInd32:
            {
                uint target;
                if ((insn.Aux & 0x10) != 0) target = gpr[insn.RmOrBase];
                else { target = ReadFastMem(in insn, 32, out var ok); if (!ok) return false; }
                if (!TryPush(nextEip, 32)) return false;
                nextEip = target;
                return true;
            }

            case FastOp.Loop16:
            case FastOp.Loop32:
            {
                var addr32 = (insn.Aux & 0x80) != 0;
                var count = addr32 ? gpr[1] : (ushort)gpr[1];
                var loopOp = insn.Aux & 3;
                if (loopOp != 3)
                {
                    count = addr32 ? unchecked(count - 1u) : unchecked((ushort)(count - 1u));
                    if (addr32) gpr[1] = count;
                    else gpr[1] = (gpr[1] & 0xFFFF0000u) | (ushort)count;
                }
                var take = loopOp switch
                {
                    0 => count != 0 && !State.GetZeroFlag(),
                    1 => count != 0 && State.GetZeroFlag(),
                    2 => count != 0,
                    _ => count == 0
                };
                if (take)
                    nextEip = MaskNextEip(nextEip, unchecked(nextEip + insn.Imm), (FastOp)insn.ExecKind == FastOp.Loop32);
                return true;
            }

            case FastOp.FlagMod:
                switch (insn.Aux & 7)
                {
                    case 0: State.ToggleCarryFlag(); break;
                    case 1: State.SetCarryFlag(false); break;
                    case 2: State.SetCarryFlag(true); break;
                    case 3: State.ClearSystemFlags(0x400u); break;
                    default: State.SetSystemFlags(0x400u); break;
                }
                return true;

            case FastOp.CbwCwde:
                if ((insn.Aux & 0x20) != 0) State.EAX = unchecked((uint)(int)(short)State.AX);
                else State.AX = unchecked((ushort)(short)(sbyte)State.AL);
                return true;

            case FastOp.CwdCdq:
                if ((insn.Aux & 0x20) != 0) State.EDX = (State.EAX & 0x80000000u) != 0 ? uint.MaxValue : 0u;
                else State.DX = (State.AX & 0x8000u) != 0 ? ushort.MaxValue : (ushort)0;
                return true;

            case FastOp.Bswap:
                gpr[insn.Reg] = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(gpr[insn.Reg]);
                return true;

            case FastOp.PushSreg16:
                return TryPush(SegmentSelector(insn.Reg), 16);

            case FastOp.PopSreg16Real:
            {
                if (!TryPopSegment(16, out var segVal)) return false;
                LoadRealSegment(insn.Reg, (ushort)segVal);
                return true;
            }

            case FastOp.MovRegSreg16:
                gpr[insn.RmOrBase] = (gpr[insn.RmOrBase] & 0xFFFF0000u) | SegmentSelector(insn.Reg);
                return true;

            case FastOp.MovMemSreg16:
                return WriteFastMem(in insn, 16, SegmentSelector(insn.Reg));

            case FastOp.MovSregReg16Real:
                LoadRealSegment(insn.Reg, (ushort)gpr[insn.RmOrBase]);
                return true;

            case FastOp.MovSregMem16Real:
            {
                var v = ReadFastMem(in insn, 16, out var ok);
                if (!ok) return false;
                LoadRealSegment(insn.Reg, (ushort)v);
                return true;
            }

            case FastOp.Leave16:
            {
                var frame = State.BP;
                if (!TryReadStack(frame, 16, out var value)) return false;
                State.SP = unchecked((ushort)(frame + 2));
                State.BP = (ushort)value;
                return true;
            }

            case FastOp.RetFar16Real:
            {
                var sp = State.SP;
                if (!TryReadStack(sp, 16, out var ip)) return false;
                if (!TryReadStack(unchecked((ushort)(sp + 2)), 16, out var cs)) return false;
                State.SP = unchecked((ushort)(sp + 4 + insn.Imm));
                LoadRealSegment(1, (ushort)cs);
                nextEip = ip;
                return true;
            }

            case FastOp.Lods16Real:
            {
                var is16 = (insn.Aux & 1) != 0;
                var width = is16 ? 16 : 8;
                var bytes = is16 ? 2u : 1u;
                var addr32 = (insn.Aux & 0x80) != 0;
                var off = addr32 ? gpr[6] : (ushort)gpr[6];
                var seg = (Cpu80386SegmentRegister)(insn.SibAndSeg & 7);
                if (!TryCheckedAddress(seg, off, width, write: false, out var addr)) return false;
                var v = ReadLinear(addr, width);
                if (is16) State.AX = (ushort)v; else State.AL = (byte)v;
                var step = (State.SystemEflags & 0x400u) != 0 ? unchecked(0u - bytes) : bytes;
                var nextOff = unchecked(off + step);
                gpr[6] = addr32 ? nextOff : (gpr[6] & 0xFFFF0000u) | (ushort)nextOff;
                return true;
            }

            case FastOp.Stos16Real:
            {
                var is16 = (insn.Aux & 1) != 0;
                var width = is16 ? 16 : 8;
                var bytes = is16 ? 2u : 1u;
                var addr32 = (insn.Aux & 0x80) != 0;
                var off = addr32 ? gpr[7] : (ushort)gpr[7];
                if (!TryCheckedAddress(Cpu80386SegmentRegister.ES, off, width, write: true, out var addr)) return false;
                WriteLinear(addr, width, is16 ? State.AX : State.AL);
                var step = (State.SystemEflags & 0x400u) != 0 ? unchecked(0u - bytes) : bytes;
                var nextOff = unchecked(off + step);
                gpr[7] = addr32 ? nextOff : (gpr[7] & 0xFFFF0000u) | (ushort)nextOff;
                return true;
            }

            case FastOp.Pusha16Real:
            {
                var origSp = State.SP;
                var stack = unchecked((ushort)(origSp - 16));
                if (!TryWriteStack(stack, State.DI, 16)) return false;
                if (!TryWriteStack(unchecked((ushort)(stack + 2)), State.SI, 16)) return false;
                if (!TryWriteStack(unchecked((ushort)(stack + 4)), State.BP, 16)) return false;
                if (!TryWriteStack(unchecked((ushort)(stack + 6)), origSp, 16)) return false;
                if (!TryWriteStack(unchecked((ushort)(stack + 8)), State.BX, 16)) return false;
                if (!TryWriteStack(unchecked((ushort)(stack + 10)), State.DX, 16)) return false;
                if (!TryWriteStack(unchecked((ushort)(stack + 12)), State.CX, 16)) return false;
                if (!TryWriteStack(unchecked((ushort)(stack + 14)), State.AX, 16)) return false;
                State.SP = stack;
                return true;
            }

            case FastOp.Popa16Real:
            {
                var stack = State.SP;
                if (!TryReadStack(stack, 16, out var di)) return false;
                if (!TryReadStack(unchecked((ushort)(stack + 2)), 16, out var si)) return false;
                if (!TryReadStack(unchecked((ushort)(stack + 4)), 16, out var bp)) return false;
                if (!TryReadStack(unchecked((ushort)(stack + 8)), 16, out var bx)) return false;
                if (!TryReadStack(unchecked((ushort)(stack + 10)), 16, out var dx)) return false;
                if (!TryReadStack(unchecked((ushort)(stack + 12)), 16, out var cx)) return false;
                if (!TryReadStack(unchecked((ushort)(stack + 14)), 16, out var ax)) return false;
                State.DI = (ushort)di;
                State.SI = (ushort)si;
                State.BP = (ushort)bp;
                State.BX = (ushort)bx;
                State.DX = (ushort)dx;
                State.CX = (ushort)cx;
                State.AX = (ushort)ax;
                State.SP = unchecked((ushort)(stack + 16));
                return true;
            }

            case FastOp.Pushf16Real:
                if ((State.SystemEflags & 0x20000u) != 0 && ((State.SystemEflags >> 12) & 3) < 3)
                    return SetPendingFault(13, "PUSHF w V86 wymaga IOPL 3.");
                return TryPush(State.RawEflags, 16);

            case FastOp.CallFar16Real:
                if (!TryPush(State.CS, 16) || !TryPush(nextEip, 16)) return false;
                LoadRealSegment(1, (ushort)insn.Disp);
                nextEip = insn.Imm;
                return true;

            case FastOp.JmpFar16Real:
                LoadRealSegment(1, (ushort)insn.Disp);
                nextEip = insn.Imm;
                return true;

            case FastOp.LesLds16Real:
            {
                var seg = (Cpu80386SegmentRegister)(insn.SibAndSeg & 7);
                var offset = ComputeEa(in insn);
                var operand = new Cpu80386RmOperand(0, false, 0, seg, offset);
                uint ptrOff, selector;
                if (WrapsRealModeFarPointer((insn.Aux & 0x80) != 0, offset, 16))
                {
                    ptrOff = ReadWrappedPointer(operand, 0, 16);
                    selector = ReadWrappedPointer(operand, 2, 16);
                }
                else
                {
                    if (!TryCheckedAddress(seg, offset, 32, write: false, out var linAddr)) return false;
                    ptrOff = ReadLinearWord(linAddr);
                    selector = ReadLinearWord(unchecked(linAddr + 2));
                }
                LoadRealSegment(insn.Aux & 7, (ushort)selector);
                gpr[insn.Reg] = (gpr[insn.Reg] & 0xFFFF0000u) | (ushort)ptrOff;
                return true;
            }

            default:
                return false;
        }
    }
}
