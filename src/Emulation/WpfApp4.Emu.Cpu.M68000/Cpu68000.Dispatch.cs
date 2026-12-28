namespace WpfApp4.Emu.Cpu.M68000;

public sealed partial class Cpu68000
{
    private static readonly byte[] OpcodeKind = BuildDispatchTable();

    private int Execute(ushort opcode) => OpcodeKind[opcode] switch
    {
        1 => 4, // NOP
        _ => ExecuteInstruction(opcode)
    };

    private int ExecuteInstruction(ushort opcode)
    {
        if (Is68020 && TryExecuteM68020(opcode, out var cycles20)) return cycles20;
        if (TryExecuteMoveExtra(opcode, out var cycles)) return cycles;
        if (TryExecuteMoveControl(opcode, out cycles)) return cycles;
        if (TryExecuteControlExtra(opcode, out cycles)) return cycles;
        if (TryExecuteAluExtra(opcode, out cycles)) return cycles;
        if (TryExecuteAlu(opcode, out cycles)) return cycles;
        if (TryExecuteShiftBit(opcode, out cycles)) return cycles;
        if ((opcode & 0xF000) == 0xA000) RaiseException(10);
        else if ((opcode & 0xF000) == 0xF000) RaiseException(11);
        else RaiseException(4);
        return 34;
    }

    private static byte[] BuildDispatchTable()
    {
        var table = new byte[ushort.MaxValue + 1];
        table[0x4E71] = 1;
        return table;
    }
}
