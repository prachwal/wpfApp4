// Pochodzi z: personal-007/src/Personal.Cpu.Intel80286/RmOperand.cs (autor: Przemyslaw Rachwal), licencja MIT.
namespace WpfApp4.Emu.Cpu.I80286;

public enum Cpu80286SegmentRegister : byte
{
    Unspecified,
    ES,
    CS,
    SS,
    DS,
}

/// <summary>
/// Operand dekodowany z bajtu ModR/M: rejestr lub adres segment:offset.
/// </summary>
public readonly struct RmOperand
{
    public bool IsMemory { get; }
    public int Register { get; }
    public ushort Segment { get; }
    public ushort Offset { get; }
    public Cpu80286SegmentRegister SegmentRegister { get; }

    public RmOperand(int register)
    {
        IsMemory = false;
        Register = register;
        Segment = 0;
        Offset = 0;
        SegmentRegister = Cpu80286SegmentRegister.Unspecified;
    }

    public RmOperand(ushort segment, ushort offset, Cpu80286SegmentRegister segmentRegister = Cpu80286SegmentRegister.Unspecified)
    {
        IsMemory = true;
        Register = 0;
        Segment = segment;
        Offset = offset;
        SegmentRegister = segmentRegister;
    }
}
