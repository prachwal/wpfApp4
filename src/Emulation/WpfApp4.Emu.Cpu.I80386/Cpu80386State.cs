using System.Numerics;
using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.I80386;

internal enum LazyFlagOp : byte
{
    None = 0,
    Logic = 1,
    Add = 2,
    Adc1 = 3,
    Sub = 4,
    Sbb1 = 5,
    Inc = 6,
    Dec = 7
}

/// <summary>Hidden segment state; Limit is the effective byte limit, including descriptor granularity.</summary>
public readonly record struct Cpu80386SegmentCache(
    ushort Selector, uint Base, uint Limit, byte AccessRights, bool Default32Bit, bool Granularity, bool Valid);

/// <summary>80386DX register storage. Instruction privilege checks belong to the CPU, not these setters.</summary>
public sealed class Cpu80386State
{
    internal readonly uint[] Gpr = new uint[8];
    internal readonly ushort[] SegmentSelectors = new ushort[6];
    internal readonly Cpu80386SegmentCache[] SegmentCaches = new Cpu80386SegmentCache[6];

    public uint EAX { get => Gpr[0]; set => Gpr[0] = value; }
    public uint EBX { get => Gpr[3]; set => Gpr[3] = value; }
    public uint ECX { get => Gpr[1]; set => Gpr[1] = value; }
    public uint EDX { get => Gpr[2]; set => Gpr[2] = value; }
    public uint ESI { get => Gpr[6]; set => Gpr[6] = value; }
    public uint EDI { get => Gpr[7]; set => Gpr[7] = value; }
    public uint EBP { get => Gpr[5]; set => Gpr[5] = value; }
    public uint ESP { get => Gpr[4]; set => Gpr[4] = value; }
    public uint EIP { get; set; }

    public ushort AX { get => (ushort)Gpr[0]; set => Gpr[0] = (Gpr[0] & 0xFFFF0000) | value; }
    public ushort BX { get => (ushort)Gpr[3]; set => Gpr[3] = (Gpr[3] & 0xFFFF0000) | value; }
    public ushort CX { get => (ushort)Gpr[1]; set => Gpr[1] = (Gpr[1] & 0xFFFF0000) | value; }
    public ushort DX { get => (ushort)Gpr[2]; set => Gpr[2] = (Gpr[2] & 0xFFFF0000) | value; }
    public ushort SI { get => (ushort)Gpr[6]; set => Gpr[6] = (Gpr[6] & 0xFFFF0000) | value; }
    public ushort DI { get => (ushort)Gpr[7]; set => Gpr[7] = (Gpr[7] & 0xFFFF0000) | value; }
    public ushort BP { get => (ushort)Gpr[5]; set => Gpr[5] = (Gpr[5] & 0xFFFF0000) | value; }
    public ushort SP { get => (ushort)Gpr[4]; set => Gpr[4] = (Gpr[4] & 0xFFFF0000) | value; }
    public ushort IP { get => (ushort)EIP; set => EIP = (EIP & 0xFFFF0000) | value; }

    public byte AL { get => (byte)Gpr[0]; set => Gpr[0] = (Gpr[0] & 0xFFFFFF00) | value; }
    public byte AH { get => (byte)(Gpr[0] >> 8); set => Gpr[0] = (Gpr[0] & 0xFFFF00FF) | ((uint)value << 8); }
    public byte BL { get => (byte)Gpr[3]; set => Gpr[3] = (Gpr[3] & 0xFFFFFF00) | value; }
    public byte BH { get => (byte)(Gpr[3] >> 8); set => Gpr[3] = (Gpr[3] & 0xFFFF00FF) | ((uint)value << 8); }
    public byte CL { get => (byte)Gpr[1]; set => Gpr[1] = (Gpr[1] & 0xFFFFFF00) | value; }
    public byte CH { get => (byte)(Gpr[1] >> 8); set => Gpr[1] = (Gpr[1] & 0xFFFF00FF) | ((uint)value << 8); }
    public byte DL { get => (byte)Gpr[2]; set => Gpr[2] = (Gpr[2] & 0xFFFFFF00) | value; }
    public byte DH { get => (byte)(Gpr[2] >> 8); set => Gpr[2] = (Gpr[2] & 0xFFFF00FF) | ((uint)value << 8); }

    // perf-reviewed 2026-12-07: width-agnostic Lazy Flags (_lazyFlagOp/_lazyShift/_lazyLeft/_lazyRight/_lazyResult) + disjoint SystemEflags;
    // combined with Pre-Decode Cache: Pc486DX2 20M cycles 653.4 -> 264.2 ms (114.7%) & V86 paged 669.6 -> 274.7 ms (110.3%), Cpu80386 Step 175.1 -> 165.5 ms (0 B).
    internal const uint CarryFlag = 1u;
    internal const uint ParityFlag = 4u;
    internal const uint AuxiliaryFlag = 0x10u;
    internal const uint ZeroFlag = 0x40u;
    internal const uint SignFlag = 0x80u;
    internal const uint OverflowFlag = 0x800u;
    internal const uint StatusFlagsMask = CarryFlag | ParityFlag | AuxiliaryFlag | ZeroFlag | SignFlag | OverflowFlag;

    private uint _eflags = 2;
    internal LazyFlagOp _lazyFlagOp;
    internal byte _lazyShift;
    internal uint _lazyLeft;
    internal uint _lazyRight;
    internal uint _lazyResult;

    internal uint EflagsMask { get; set; } = 0x00037FD5u;

    internal uint SystemEflags
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _eflags;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetSystemFlags(uint bits) => _eflags |= bits;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ClearSystemFlags(uint bits) => _eflags &= ~bits;

    internal uint RawEflags
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _lazyFlagOp == LazyFlagOp.None ? _eflags : MaterializeFlags();
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            _eflags = value;
            _lazyFlagOp = LazyFlagOp.None;
        }
    }

    // Intel 80386 PRM 2.3.4/4.1.1: RF/VM are present; AC/ID and other reserved bits are not.
    public uint EFLAGS
    {
        get => RawEflags;
        set
        {
            _eflags = (value & EflagsMask) | 2u;
            _lazyFlagOp = LazyFlagOp.None;
        }
    }

    public ushort Flags
    {
        get => (ushort)RawEflags;
        set => EFLAGS = (RawEflags & 0xFFFF0000u) | value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal uint MaterializeFlags()
    {
        var op = _lazyFlagOp;
        var shift = _lazyShift;
        var left = _lazyLeft;
        var right = _lazyRight;
        var result = _lazyResult;
        var flags = _eflags;
        if (op == LazyFlagOp.Logic)
        {
            flags &= ~(CarryFlag | OverflowFlag | SignFlag | ZeroFlag | ParityFlag);
        }
        else if (op >= LazyFlagOp.Inc)
        {
            flags &= ~(OverflowFlag | AuxiliaryFlag | SignFlag | ZeroFlag | ParityFlag);
            if (((op == LazyFlagOp.Dec ? left : result) << shift) == 0x80000000u) flags |= OverflowFlag;
            if (((left ^ 1u ^ result) & 0x10u) != 0) flags |= AuxiliaryFlag;
        }
        else
        {
            flags &= ~StatusFlagsMask;
            bool cf, of;
            if (op <= LazyFlagOp.Adc1)
            {
                cf = op == LazyFlagOp.Add ? result < left : result <= left;
                of = (int)((~(left ^ right) & (left ^ result)) << shift) < 0;
            }
            else
            {
                cf = op == LazyFlagOp.Sub ? left < right : left <= right;
                of = (int)(((left ^ right) & (left ^ result)) << shift) < 0;
            }
            if (cf) flags |= CarryFlag;
            if (of) flags |= OverflowFlag;
            if (((left ^ right ^ result) & 0x10u) != 0) flags |= AuxiliaryFlag;
        }
        if ((int)(result << shift) < 0) flags |= SignFlag;
        if (result == 0) flags |= ZeroFlag;
        if ((BitOperations.PopCount(result & 0xFFu) & 1) == 0) flags |= ParityFlag;
        _eflags = flags;
        _lazyFlagOp = LazyFlagOp.None;
        return flags;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetLazyAdd(uint left, uint right, uint result, byte shift)
    {
        _lazyLeft = left;
        _lazyRight = right;
        _lazyResult = result;
        _lazyShift = shift;
        _lazyFlagOp = LazyFlagOp.Add;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetLazyAdc1(uint left, uint right, uint result, byte shift)
    {
        _lazyLeft = left;
        _lazyRight = right;
        _lazyResult = result;
        _lazyShift = shift;
        _lazyFlagOp = LazyFlagOp.Adc1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetLazySub(uint left, uint right, uint result, byte shift)
    {
        _lazyLeft = left;
        _lazyRight = right;
        _lazyResult = result;
        _lazyShift = shift;
        _lazyFlagOp = LazyFlagOp.Sub;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetLazySbb1(uint left, uint right, uint result, byte shift)
    {
        _lazyLeft = left;
        _lazyRight = right;
        _lazyResult = result;
        _lazyShift = shift;
        _lazyFlagOp = LazyFlagOp.Sbb1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetLazyLogic(uint result, byte shift)
    {
        if (_lazyFlagOp >= LazyFlagOp.Add)
            _eflags = (_eflags & ~AuxiliaryFlag) | ((_lazyLeft ^ _lazyRight ^ _lazyResult) & AuxiliaryFlag);
        _lazyResult = result;
        _lazyShift = shift;
        _lazyFlagOp = LazyFlagOp.Logic;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetLazyIncDec(uint value, uint result, byte shift, LazyFlagOp op)
    {
        if (_lazyFlagOp is not LazyFlagOp.None and < LazyFlagOp.Inc)
            _eflags = GetCarryFlag() ? (_eflags | CarryFlag) : (_eflags & ~CarryFlag);
        _lazyLeft = value;
        _lazyRight = 1u;
        _lazyResult = result;
        _lazyShift = shift;
        _lazyFlagOp = op;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool GetZeroFlag() => _lazyFlagOp != LazyFlagOp.None ? _lazyResult == 0 : (_eflags & ZeroFlag) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool GetSignFlag() => _lazyFlagOp != LazyFlagOp.None ? (int)(_lazyResult << _lazyShift) < 0 : (_eflags & SignFlag) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool GetCarryFlag() => _lazyFlagOp switch
    {
        LazyFlagOp.None or LazyFlagOp.Inc or LazyFlagOp.Dec => (_eflags & CarryFlag) != 0,
        LazyFlagOp.Logic => false,
        LazyFlagOp.Add => _lazyResult < _lazyLeft,
        LazyFlagOp.Sub => _lazyLeft < _lazyRight,
        LazyFlagOp.Adc1 => _lazyResult <= _lazyLeft,
        _ => _lazyLeft <= _lazyRight
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool GetOverflowFlag() => _lazyFlagOp switch
    {
        LazyFlagOp.None => (_eflags & OverflowFlag) != 0,
        LazyFlagOp.Logic => false,
        LazyFlagOp.Add or LazyFlagOp.Adc1 => (int)((~(_lazyLeft ^ _lazyRight) & (_lazyLeft ^ _lazyResult)) << _lazyShift) < 0,
        LazyFlagOp.Sub or LazyFlagOp.Sbb1 => (int)(((_lazyLeft ^ _lazyRight) & (_lazyLeft ^ _lazyResult)) << _lazyShift) < 0,
        LazyFlagOp.Inc => (_lazyResult << _lazyShift) == 0x80000000u,
        _ => (_lazyLeft << _lazyShift) == 0x80000000u
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool GetParityFlag() => _lazyFlagOp != LazyFlagOp.None
        ? (BitOperations.PopCount(_lazyResult & 0xFFu) & 1) == 0
        : (_eflags & ParityFlag) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool GetAuxiliaryFlag() => _lazyFlagOp >= LazyFlagOp.Add
        ? ((_lazyLeft ^ _lazyRight ^ _lazyResult) & AuxiliaryFlag) != 0
        : (_eflags & AuxiliaryFlag) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetCarryFlag(bool value)
    {
        if (_lazyFlagOp is LazyFlagOp.None or LazyFlagOp.Inc or LazyFlagOp.Dec)
        {
            if (value) _eflags |= CarryFlag;
            else _eflags &= ~CarryFlag;
            return;
        }
        var flags = MaterializeFlags();
        _eflags = value ? flags | CarryFlag : flags & ~CarryFlag;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ToggleCarryFlag()
    {
        if (_lazyFlagOp is LazyFlagOp.None or LazyFlagOp.Inc or LazyFlagOp.Dec)
        {
            _eflags ^= CarryFlag;
            return;
        }
        var flags = MaterializeFlags();
        _eflags = flags ^ CarryFlag;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool EvaluateCondition(int condition)
    {
        if (condition == 4) return GetZeroFlag();
        if (condition == 5) return !GetZeroFlag();
        if (_lazyFlagOp == LazyFlagOp.Sub)
        {
            switch (condition)
            {
                case 2: return _lazyLeft < _lazyRight;
                case 3: return _lazyLeft >= _lazyRight;
                case 6: return _lazyLeft <= _lazyRight;
                case 7: return _lazyLeft > _lazyRight;
                case 8: return (int)(_lazyResult << _lazyShift) < 0;
                case 9: return (int)(_lazyResult << _lazyShift) >= 0;
                case 12: return (int)(_lazyLeft << _lazyShift) < (int)(_lazyRight << _lazyShift);
                case 13: return (int)(_lazyLeft << _lazyShift) >= (int)(_lazyRight << _lazyShift);
                case 14: return (int)(_lazyLeft << _lazyShift) <= (int)(_lazyRight << _lazyShift);
                case 15: return (int)(_lazyLeft << _lazyShift) > (int)(_lazyRight << _lazyShift);
            }
        }
        return condition switch
        {
            0 => GetOverflowFlag(),
            1 => !GetOverflowFlag(),
            2 => GetCarryFlag(),
            3 => !GetCarryFlag(),
            6 => GetCarryFlag() || GetZeroFlag(),
            7 => !GetCarryFlag() && !GetZeroFlag(),
            8 => GetSignFlag(),
            9 => !GetSignFlag(),
            10 => GetParityFlag(),
            11 => !GetParityFlag(),
            12 => GetSignFlag() != GetOverflowFlag(),
            13 => GetSignFlag() == GetOverflowFlag(),
            14 => GetZeroFlag() || GetSignFlag() != GetOverflowFlag(),
            _ => !GetZeroFlag() && GetSignFlag() == GetOverflowFlag()
        };
    }

    public ushort CS { get => SegmentSelectors[1]; set => SegmentSelectors[1] = value; }
    public ushort DS { get => SegmentSelectors[3]; set => SegmentSelectors[3] = value; }
    public ushort SS { get => SegmentSelectors[2]; set => SegmentSelectors[2] = value; }
    public ushort ES { get => SegmentSelectors[0]; set => SegmentSelectors[0] = value; }
    public ushort FS { get => SegmentSelectors[4]; set => SegmentSelectors[4] = value; }
    public ushort GS { get => SegmentSelectors[5]; set => SegmentSelectors[5] = value; }
    public Cpu80386SegmentCache CsCache { get => SegmentCaches[1]; set => SegmentCaches[1] = value; }
    public Cpu80386SegmentCache DsCache { get => SegmentCaches[3]; set => SegmentCaches[3] = value; }
    public Cpu80386SegmentCache SsCache { get => SegmentCaches[2]; set => SegmentCaches[2] = value; }
    public Cpu80386SegmentCache EsCache { get => SegmentCaches[0]; set => SegmentCaches[0] = value; }
    public Cpu80386SegmentCache FsCache { get => SegmentCaches[4]; set => SegmentCaches[4] = value; }
    public Cpu80386SegmentCache GsCache { get => SegmentCaches[5]; set => SegmentCaches[5] = value; }

    public uint CR0 { get; set; }
    public bool ProtectedModeEntryCplZero { get; set; }
    public uint CR2 { get; set; }
    public uint CR3 { get; set; }
    public uint DR0 { get; set; }
    public uint DR1 { get; set; }
    public uint DR2 { get; set; }
    public uint DR3 { get; set; }
    public uint DR6 { get; set; }
    public uint DR7 { get; set; }
    public uint TR3 { get; set; }
    public uint TR4 { get; set; }
    public uint TR5 { get; set; }
    public uint TR6 { get; set; }
    public uint TR7 { get; set; }
    public uint GdtrBase { get; set; }
    public ushort GdtrLimit { get; set; }
    public uint IdtrBase { get; set; }
    public ushort IdtrLimit { get; set; }
    public ushort LdtrSelector { get; set; }
    public ushort TrSelector { get; set; }
    public Cpu80386SegmentCache LdtrCache { get; set; }
    public Cpu80386SegmentCache TrCache { get; set; }
    public ushort IoMapBase { get; set; }
    public bool Halted { get; set; }
    public bool Shutdown { get; set; }
    public bool PendingMaskableInterrupt { get; set; }
    public byte MaskableInterruptVector { get; set; }
    public bool PendingNmi { get; set; }

    public void Reset() => Reset(Cpu80386Model.I80386DX);

    internal static uint GetEflagsMask(Cpu80386Model model) => model switch
    {
        Cpu80386Model.I80386DX => 0x00037FD5u,
        Cpu80386Model.I80486SX or Cpu80386Model.I80486DX => 0x00077FD5u,
        Cpu80386Model.I80486DX2 => 0x00277FD5u,
        _ => throw new ArgumentOutOfRangeException(nameof(model))
    };

    internal void Reset(Cpu80386Model model)
    {
        // Intel 80386 PRM 10.1/10.2; Intel386 DX datasheet 231630-011, table 2-7.
        // https://pdos.csail.mit.edu/6.828/2016/readings/i386/s10_02.htm
        // Undefined registers/bits use deterministic zero, not an asserted hardware reset value.
        EAX = EBX = ECX = ESI = EDI = EBP = ESP = 0;
        EflagsMask = GetEflagsMask(model);
        EDX = model switch
        {
            Cpu80386Model.I80386DX => 0x00000300u,
            Cpu80386Model.I80486SX => 0x00000420u,
            Cpu80386Model.I80486DX => 0x00000410u,
            Cpu80386Model.I80486DX2 => 0x00000430u,
            _ => throw new ArgumentOutOfRangeException(nameof(model))
        };
        EIP = 0xFFF0;
        EFLAGS = 2;
        CS = 0xF000;
        DS = SS = ES = FS = GS = 0;
        CsCache = new(CS, 0xFFFF0000, 0xFFFF, 0x9B, false, false, true);
        DsCache = SsCache = EsCache = FsCache = GsCache = new(0, 0, 0xFFFF, 0x93, false, false, true);
        // PRM 10.1: ET is 0 without a 387 (or with a 287). FPU attachment is deferred to I307.
        CR0 = model == Cpu80386Model.I80386DX ? 0 : 0x60000010u;
        CR2 = CR3 = DR0 = DR1 = DR2 = DR3 = DR6 = DR7 = TR3 = TR4 = TR5 = TR6 = TR7 = 0;
        ProtectedModeEntryCplZero = false;
        GdtrBase = IdtrBase = 0;
        GdtrLimit = LdtrSelector = TrSelector = IoMapBase = 0;
        IdtrLimit = 0x03FF;
        LdtrCache = TrCache = default;
        Halted = Shutdown = PendingMaskableInterrupt = PendingNmi = false;
        MaskableInterruptVector = 0;
    }
}
