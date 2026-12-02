// Pochodzi z: personal-007/src/Personal.Cpu.Intel8086/RmOperand.cs (autor: Przemyslaw Rachwal), licencja MIT.
namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>
/// Operand dekodowany z bajtu ModR/M: rejestr lub adres segment:offset.
/// </summary>
public readonly struct RmOperand
{
    public bool IsMemory { get; }
    public int Register { get; }
    public ushort Segment { get; }
    public ushort Offset { get; }
    public uint Offset32 { get; }

    public RmOperand(int register)
    {
        IsMemory = false;
        Register = register;
        Segment = 0;
        Offset = 0;
        Offset32 = 0;
    }

    public RmOperand(ushort segment, ushort offset)
        : this(segment, (uint)offset)
    {
    }

    public RmOperand(ushort segment, uint offset)
    {
        IsMemory = true;
        Register = 0;
        Segment = segment;
        Offset = (ushort)offset;
        Offset32 = offset;
    }
}
