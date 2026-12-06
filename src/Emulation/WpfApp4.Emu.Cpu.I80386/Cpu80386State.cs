namespace WpfApp4.Emu.Cpu.I80386;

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

    private uint _eflags = 2;
    internal uint EflagsMask { get; set; } = 0x00037FD5u;
    internal uint RawEflags { get => _eflags; set => _eflags = value; }
    // Intel 80386 PRM 2.3.4/4.1.1: RF/VM are present; AC/ID and other reserved bits are not.
    public uint EFLAGS { get => _eflags; set => _eflags = (value & EflagsMask) | 2; }
    public ushort Flags { get => (ushort)_eflags; set => EFLAGS = (_eflags & 0xFFFF0000) | value; }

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
