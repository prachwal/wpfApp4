// Pochodzi z: personal-007/src/Personal.Cpu.Intel80286/Intel80286State.cs (autor: Przemyslaw Rachwal), licencja MIT.
namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>Hidden descriptor state retained after a segment-register load.</summary>
public readonly record struct Cpu80286SegmentCache(
    ushort Selector,
    uint Base,
    ushort Limit,
    byte AccessRights,
    bool Valid);

/// <summary>
/// Rejestry i flagi procesora Intel 80286.
/// </summary>
public sealed class Cpu80286State
{
    // --- general-purpose (16-bit, each also addressable as two 8-bit halves) ---
    public ushort AX { get; set; }
    public ushort BX { get; set; }
    public ushort CX { get; set; }
    public ushort DX { get; set; }

    public byte AL { get => (byte)AX; set => AX = (ushort)((AX & 0xFF00) | value); }
    public byte AH { get => (byte)(AX >> 8); set => AX = (ushort)((AX & 0x00FF) | (value << 8)); }
    public byte BL { get => (byte)BX; set => BX = (ushort)((BX & 0xFF00) | value); }
    public byte BH { get => (byte)(BX >> 8); set => BX = (ushort)((BX & 0x00FF) | (value << 8)); }
    public byte CL { get => (byte)CX; set => CX = (ushort)((CX & 0xFF00) | value); }
    public byte CH { get => (byte)(CX >> 8); set => CX = (ushort)((CX & 0x00FF) | (value << 8)); }
    public byte DL { get => (byte)DX; set => DX = (ushort)((DX & 0xFF00) | value); }
    public byte DH { get => (byte)(DX >> 8); set => DX = (ushort)((DX & 0x00FF) | (value << 8)); }

    // --- index/pointer (16-bit only) ---
    public ushort SI { get; set; }
    public ushort DI { get; set; }
    public ushort BP { get; set; }
    public ushort SP { get; set; }

    // --- segment registers ---
    public ushort CS { get; set; }
    public ushort DS { get; set; }
    public ushort SS { get; set; }
    public ushort ES { get; set; }

    /// <summary>Instruction pointer — offset into CS.</summary>
    public ushort IP { get; set; }
    public ushort MachineStatusWord { get; set; }
    public bool ProtectedModeEntryPending { get; set; }
    public ushort GdtrLimit { get; set; }
    public uint GdtrBase { get; set; }
    public ushort IdtrLimit { get; set; }
    public uint IdtrBase { get; set; }
    public ushort LdtrSelector { get; set; }
    public Cpu80286SegmentCache LdtrCache { get; set; }
    public ushort TrSelector { get; set; }
    public Cpu80286SegmentCache TrCache { get; set; }
    public Cpu80286SegmentCache CsCache { get; set; }
    public Cpu80286SegmentCache DsCache { get; set; }
    public Cpu80286SegmentCache SsCache { get; set; }
    public Cpu80286SegmentCache EsCache { get; set; }

    public bool ProtectedModeEnabled => (MachineStatusWord & 1) != 0;

    // --- flags ---
    public bool CF { get; set; }
    public bool PF { get; set; }
    public bool AF { get; set; }
    public bool ZF { get; set; }
    public bool SF { get; set; }
    public bool TF { get; set; }
    public bool IF { get; set; }
    public bool DF { get; set; }
    public bool OF { get; set; }
    public bool NT { get; set; }
    public byte IOPL { get; set; }

    /// <summary>
    /// Packed FLAGS register, including the 80286 IOPL and nested-task flags.
    /// </summary>
    public ushort Flags
    {
        get => (ushort)(
            0x0002 // reserved bit 1 is fixed at 1
            | (CF ? 0x0001 : 0)
            | (PF ? 0x0004 : 0)
            | (AF ? 0x0010 : 0)
            | (ZF ? 0x0040 : 0)
            | (SF ? 0x0080 : 0)
            | (TF ? 0x0100 : 0)
            | (IF ? 0x0200 : 0)
            | (DF ? 0x0400 : 0)
            | (OF ? 0x0800 : 0)
            | ((IOPL & 3) << 12)
            | (NT ? 0x4000 : 0));
        set
        {
            CF = (value & 0x0001) != 0;
            PF = (value & 0x0004) != 0;
            AF = (value & 0x0010) != 0;
            ZF = (value & 0x0040) != 0;
            SF = (value & 0x0080) != 0;
            TF = (value & 0x0100) != 0;
            IF = (value & 0x0200) != 0;
            DF = (value & 0x0400) != 0;
            OF = (value & 0x0800) != 0;
            IOPL = (byte)((value >> 12) & 3);
            NT = (value & 0x4000) != 0;
        }
    }

    public bool Halted { get; set; }
    public bool Shutdown { get; set; }

    /// <summary>Level-style pending flag for the maskable interrupt line (INTR) — set via Intel80286Cpu.RequestInterrupt.</summary>
    public bool PendingMaskableInterrupt { get; set; }

    /// <summary>The 8-bit vector supplied with the pending maskable interrupt.</summary>
    public byte MaskableInterruptVector { get; set; }

    /// <summary>Edge-latched non-maskable interrupt — set via Intel80286Cpu.RequestNmi, stays pending
    /// until serviced even if the requester doesn't hold anything (real NMI is edge-triggered).</summary>
    public bool PendingNmi { get; set; }

    /// <summary>Resetuje rejestry i stan przerwań do wektora startowego 80286.</summary>
    public void Reset()
    {
        AX = BX = CX = DX = 0;
        SI = DI = BP = SP = 0;
        CS = 0xF000;
        IP = 0xFFF0;
        DS = SS = ES = 0;
        MachineStatusWord = GdtrLimit = IdtrLimit = 0;
        ProtectedModeEntryPending = false;
        GdtrBase = IdtrBase = 0;
        LdtrSelector = TrSelector = 0;
        LdtrCache = TrCache = default;
        CsCache = new(0xF000, 0x000F0000, 0xFFFF, 0x9B, true);
        DsCache = new(0, 0, 0xFFFF, 0x93, true);
        SsCache = new(0, 0, 0xFFFF, 0x93, true);
        EsCache = new(0, 0, 0xFFFF, 0x93, true);
        CF = PF = AF = ZF = SF = TF = IF = DF = OF = NT = false;
        IOPL = 0;
        Halted = false;
        Shutdown = false;
        PendingMaskableInterrupt = false;
        MaskableInterruptVector = 0;
        PendingNmi = false;
    }

    /// <summary>Tworzy kopię rejestrów, flag i stanu przerwań.</summary>
    public Cpu80286State Clone() => new()
    {
        AX = AX,
        BX = BX,
        CX = CX,
        DX = DX,
        SI = SI,
        DI = DI,
        BP = BP,
        SP = SP,
        CS = CS,
        DS = DS,
        SS = SS,
        ES = ES,
        IP = IP,
        MachineStatusWord = MachineStatusWord,
        ProtectedModeEntryPending = ProtectedModeEntryPending,
        GdtrLimit = GdtrLimit,
        GdtrBase = GdtrBase,
        IdtrLimit = IdtrLimit,
        IdtrBase = IdtrBase,
        LdtrSelector = LdtrSelector,
        LdtrCache = LdtrCache,
        TrSelector = TrSelector,
        TrCache = TrCache,
        CsCache = CsCache,
        DsCache = DsCache,
        SsCache = SsCache,
        EsCache = EsCache,
        CF = CF,
        PF = PF,
        AF = AF,
        ZF = ZF,
        SF = SF,
        TF = TF,
        IF = IF,
        DF = DF,
        OF = OF,
        NT = NT,
        IOPL = IOPL,
        Halted = Halted,
        Shutdown = Shutdown,
        PendingMaskableInterrupt = PendingMaskableInterrupt,
        MaskableInterruptVector = MaskableInterruptVector,
        PendingNmi = PendingNmi,
    };

}
