namespace WpfApp4.Emu.Cpu.M68030;

/// <summary>Optional coprocessor hook for Motorola 68881/68882 FPU (cpID = 1, opcodes $F200–$F3FF).</summary>
public interface IM68kFpu
{
    bool TryExecute(Cpu68030 cpu, ushort opcode, out int cycles);
    void Reset();
}
