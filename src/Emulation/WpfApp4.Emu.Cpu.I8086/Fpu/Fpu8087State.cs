// Pochodzi z: cpu-vibe-011 (CpuVibe.Intel8086/Fpu8087State.cs), autor: Przemyslaw Rachwal.
namespace WpfApp4.Emu.Cpu.I8086.Fpu;

/// <summary>
/// Intel 8087 coprocessor state — the 8-deep register stack plus the control/status words. See
/// docs/intel-8087/01-registers-data-formats.md. Extended-precision (80-bit) registers are
/// modeled as <see cref="double"/> — the doc's own recommended first cut (Option 1): correct
/// instruction-set coverage, not bit-exact 80-bit rounding. Upgrade to a custom 80-bit struct
/// only if a test demands it (Karpathy simplicity principle, per 05-implementation-plan.md).
/// </summary>
public class Fpu8087State
{
    /// <summary>Po zasileniu CW = 037Fh (jak po FINIT): wszystkie wyjątki zamaskowane.</summary>
    public Fpu8087State() => ControlWord = 0x037F;

    /// <summary>The 8 physical stack slots — index via <see cref="PhysicalIndex"/>, not directly,
    /// since <see cref="Top"/> rotates which physical slot is "st0".</summary>
    public double[] Stack { get; set; } = new double[8];

    /// <summary>Physical index of st0 (0-7) — the status word's packed <c>TOP</c> field.</summary>
    public int Top { get; set; }

    /// <summary>True for each of the 8 physical slots currently holding a pushed value — needed
    /// to detect stack overflow (push when the target slot is already occupied) and underflow
    /// (pop/read an empty slot), since <see cref="Top"/> alone doesn't distinguish "empty" from
    /// "holds zero.0" — see docs/intel-8087/04-exceptions-quirks.md.</summary>
    public bool[] SlotOccupied { get; set; } = new bool[8];

    // --- wskaźniki środowiska (FSTENV/FSAVE): ostatni rozkaz ESC i ostatni operand pamięci ---

    /// <summary>Selektor/segment adresu ostatniego rozkazu ESC (w trybie rzeczywistym – CS).</summary>
    public ushort IpSelector { get; set; }

    /// <summary>Offset adresu ostatniego rozkazu ESC (IP).</summary>
    public uint IpOffset { get; set; }

    /// <summary>11-bitowy kod ostatniego rozkazu: bity 10–8 = D8..DF, bity 7–0 = bajt ModR/M.</summary>
    public ushort Opcode { get; set; }

    /// <summary>Selektor/segment ostatniego operandu pamięci.</summary>
    public ushort DataSelector { get; set; }

    /// <summary>Offset ostatniego operandu pamięci.</summary>
    public uint DataOffset { get; set; }

    // --- control word fields (docs/intel-8087/01-registers-data-formats.md) ---

    /// <summary>Rounding control, CW bits 11-10: 0=nearest/even, 1=down(-inf), 2=up(+inf), 3=chop.</summary>
    public int RoundingControl { get; set; }

    /// <summary>Precision control, CW bits 9-8: 0=single, 2=double, 3=extended (1=reserved).</summary>
    public int PrecisionControl { get; set; }

    public bool PrecisionMask { get; set; }
    public bool UnderflowMask { get; set; }
    public bool OverflowMask { get; set; }
    public bool ZeroDivideMask { get; set; }
    public bool DenormalMask { get; set; }
    public bool InvalidMask { get; set; }

    /// <summary>IC (bit 12) słowa sterującego: tryb nieskończoności; false = projektywny.</summary>
    public bool InfinityControl { get; set; }

    public ushort ControlWord
    {
        get => (ushort)(
            0x0040 // bit 6 fixed at 1 — the documented 0x037F default has it set, and this
                   // emulator doesn't model whatever real 8087 semantics it carries (IEM/
                   // reserved — genuinely unclear even from primary sources, see
                   // docs/intel-8087/04-exceptions-quirks.md's "undocumented boundary" note);
                   // without a fixed value here, round-tripping a loaded 0x037F would silently
                   // drop this bit and never produce 0x037F back out, the same fixed-bits pattern
                   // Cpu8086State.Flags already uses for its own always-1 reserved bit
            | (InfinityControl ? 0x1000 : 0) // IC (bit 12): 0 = projektywna (8087/287 po FINIT), 1 = afiniczna; wpływa na porównania +-inf
            | ((RoundingControl & 3) << 10)
            | ((PrecisionControl & 3) << 8)
            | (PrecisionMask ? 0x0020 : 0)
            | (UnderflowMask ? 0x0010 : 0)
            | (OverflowMask ? 0x0008 : 0)
            | (ZeroDivideMask ? 0x0004 : 0)
            | (DenormalMask ? 0x0002 : 0)
            | (InvalidMask ? 0x0001 : 0));
        set
        {
            InfinityControl = (value & 0x1000) != 0;
            RoundingControl = (value >> 10) & 3;
            PrecisionControl = (value >> 8) & 3;
            PrecisionMask = (value & 0x0020) != 0;
            UnderflowMask = (value & 0x0010) != 0;
            OverflowMask = (value & 0x0008) != 0;
            ZeroDivideMask = (value & 0x0004) != 0;
            DenormalMask = (value & 0x0002) != 0;
            InvalidMask = (value & 0x0001) != 0;
        }
    }

    // --- status word fields ---

    public bool Busy { get; set; }
    public bool C3 { get; set; }
    public bool C2 { get; set; }
    public bool C1 { get; set; }
    public bool C0 { get; set; }
    public bool PrecisionError { get; set; }
    public bool UnderflowError { get; set; }
    public bool OverflowError { get; set; }
    public bool ZeroDivideError { get; set; }
    public bool DenormalError { get; set; }
    public bool InvalidError { get; set; }

    /// <summary>Error summary — OR of the six exception flags. Computed, not stored, per the doc:
    /// "the OR of all six unmasked exception bits". Note this repo's model raises the flag
    /// regardless of masking (matching a real status-word read) — masking only decides whether an
    /// interrupt would also fire, which this emulator doesn't model (see Execute's own doc note).</summary>
    public bool ErrorSummary =>
        PrecisionError || UnderflowError || OverflowError || ZeroDivideError || DenormalError || InvalidError;

    public ushort StatusWord
    {
        get => (ushort)(
            (Busy ? 0x8000 : 0)
            | (C3 ? 0x4000 : 0)
            | ((Top & 7) << 11)
            | (C2 ? 0x0400 : 0)
            | (C1 ? 0x0200 : 0)
            | (C0 ? 0x0100 : 0)
            | (ErrorSummary ? 0x0080 : 0)
            | (PrecisionError ? 0x0020 : 0)
            | (UnderflowError ? 0x0010 : 0)
            | (OverflowError ? 0x0008 : 0)
            | (ZeroDivideError ? 0x0004 : 0)
            | (DenormalError ? 0x0002 : 0)
            | (InvalidError ? 0x0001 : 0));
        set
        {
            Busy = (value & 0x8000) != 0;
            C3 = (value & 0x4000) != 0;
            Top = (value >> 11) & 7;
            C2 = (value & 0x0400) != 0;
            C1 = (value & 0x0200) != 0;
            C0 = (value & 0x0100) != 0;
            // ES (bit 7) intentionally not settable — it's derived from the six flags below, same
            // as the getter computes it; a caller restoring a saved status word (FRSTOR, not yet
            // implemented) would set the six flags directly, which recomputes ES for free.
            PrecisionError = (value & 0x0020) != 0;
            UnderflowError = (value & 0x0010) != 0;
            OverflowError = (value & 0x0008) != 0;
            ZeroDivideError = (value & 0x0004) != 0;
            DenormalError = (value & 0x0002) != 0;
            InvalidError = (value & 0x0001) != 0;
        }
    }

    public Fpu8087State Clone()
    {
        var clone = (Fpu8087State)MemberwiseClone();
        clone.Stack = (double[])Stack.Clone();
        clone.SlotOccupied = (bool[])SlotOccupied.Clone();
        return clone;
    }

    public void CopyFrom(Fpu8087State source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (Stack.Length != 8 || SlotOccupied.Length != 8 || source.Stack.Length != 8 || source.SlotOccupied.Length != 8)
            throw new InvalidDataException("Stan 8087 ma nieprawidłowy rozmiar stosu.");
        Array.Copy(source.Stack, Stack, 8);
        Array.Copy(source.SlotOccupied, SlotOccupied, 8);
        Top = source.Top;
        IpSelector = source.IpSelector; IpOffset = source.IpOffset; Opcode = source.Opcode;
        DataSelector = source.DataSelector; DataOffset = source.DataOffset;
        RoundingControl = source.RoundingControl; PrecisionControl = source.PrecisionControl;
        PrecisionMask = source.PrecisionMask; UnderflowMask = source.UnderflowMask; OverflowMask = source.OverflowMask;
        ZeroDivideMask = source.ZeroDivideMask; DenormalMask = source.DenormalMask; InvalidMask = source.InvalidMask;
        InfinityControl = source.InfinityControl;
        Busy = source.Busy; C3 = source.C3; C2 = source.C2; C1 = source.C1; C0 = source.C0;
        PrecisionError = source.PrecisionError; UnderflowError = source.UnderflowError; OverflowError = source.OverflowError;
        ZeroDivideError = source.ZeroDivideError; DenormalError = source.DenormalError; InvalidError = source.InvalidError;
    }

    /// <summary>FINIT/reset: control word to the documented default <c>0x037F</c> (round-nearest,
    /// extended precision, all six exceptions masked — the exact bit meaning of CW bits 6-7 on
    /// real 8087 hardware, an IEM/reserved split not modeled here, doesn't affect any behavior
    /// this emulator implements — see docs/intel-8087/04-exceptions-quirks.md's "undocumented
    /// boundary" note), status word cleared, stack empty, TOP=0.</summary>
    public void Reset()
    {
        ControlWord = 0x037F;
        StatusWord = 0;
        Array.Clear(Stack);
        Array.Clear(SlotOccupied);
        IpSelector = DataSelector = Opcode = 0;
        IpOffset = DataOffset = 0;
    }
}
