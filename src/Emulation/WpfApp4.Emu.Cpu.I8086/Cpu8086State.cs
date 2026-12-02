// Pochodzi z: personal-007/src/Personal.Cpu.Intel8086/Intel8086State.cs (autor: Przemyslaw Rachwal), licencja MIT.
namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>
/// Rejestry i flagi procesora Intel 8086.
/// </summary>
public sealed class Cpu8086State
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

    /// <summary>
    /// Packed FLAGS register: bit layout — O D I T S Z A P C (11..0), with fixed reserved bits
    /// real 8086 silicon always reads a specific way regardless of what's written: bit 1 always 1,
    /// bits 3/5 always 0, bits 12-15 always 1 (a documented CPU-generation-detection difference
    /// from the 80286+ — see docs/emulation/archive/tasks/E24-cpu-8086.md).
    /// </summary>
    public ushort Flags
    {
        get => (ushort)(
            0xF002 // bits 12-15 and bit 1 fixed at 1
            | (CF ? 0x0001 : 0)
            | (PF ? 0x0004 : 0)
            | (AF ? 0x0010 : 0)
            | (ZF ? 0x0040 : 0)
            | (SF ? 0x0080 : 0)
            | (TF ? 0x0100 : 0)
            | (IF ? 0x0200 : 0)
            | (DF ? 0x0400 : 0)
            | (OF ? 0x0800 : 0));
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
        }
    }

    public bool Halted { get; set; }

    /// <summary>Level-style pending flag for the maskable interrupt line (INTR) — set via Intel8086Cpu.RequestInterrupt.</summary>
    public bool PendingMaskableInterrupt { get; set; }

    /// <summary>The 8-bit vector supplied with the pending maskable interrupt.</summary>
    public byte MaskableInterruptVector { get; set; }

    /// <summary>Edge-latched non-maskable interrupt — set via Intel8086Cpu.RequestNmi, stays pending
    /// until serviced even if the requester doesn't hold anything (real NMI is edge-triggered).</summary>
    public bool PendingNmi { get; set; }

    /// <summary>Resetuje rejestry i stan przerwań do wektora startowego 8086.</summary>
    public void Reset()
    {
        AX = BX = CX = DX = 0;
        SI = DI = BP = SP = 0;
        CS = 0xFFFF;
        DS = SS = ES = IP = 0;
        CF = PF = AF = ZF = SF = TF = IF = DF = OF = false;
        Halted = false;
        PendingMaskableInterrupt = false;
        MaskableInterruptVector = 0;
        PendingNmi = false;
    }

    /// <summary>Tworzy kopię rejestrów, flag i stanu przerwań.</summary>
    public Cpu8086State Clone() => new()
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
        CF = CF,
        PF = PF,
        AF = AF,
        ZF = ZF,
        SF = SF,
        TF = TF,
        IF = IF,
        DF = DF,
        OF = OF,
        Halted = Halted,
        PendingMaskableInterrupt = PendingMaskableInterrupt,
        MaskableInterruptVector = MaskableInterruptVector,
        PendingNmi = PendingNmi,
    };

}
