namespace WpfApp4.Emu.Cpu.I80386;

public sealed partial class Cpu80386
{
    private static readonly byte[] BaseOpcodeCycles = CreateBaseOpcodeCycles();

    private static byte[] CreateBaseOpcodeCycles()
    {
        var table = new byte[256];
        Array.Fill(table, (byte)2);
        for (var op = 0x70; op <= 0x7F; op++) table[op] = 3;
        table[0x63] = 20;
        table[0x90] = 3;
        table[0x9A] = 13;
        table[0x9B] = 3;
        table[0xA4] = table[0xA5] = table[0xA6] = table[0xA7] = 7;
        table[0xAA] = table[0xAB] = table[0xAC] = table[0xAD] = table[0xAE] = table[0xAF] = 7;
        table[0xC2] = 11;
        table[0xC3] = 10;
        table[0xCA] = table[0xCB] = 15;
        table[0xCF] = 32;
        table[0xD7] = 11;
        table[0xE8] = table[0xE9] = table[0xEB] = 7;
        table[0xEA] = 11;
        return table;
    }

    // PRM 1986 base clocks, simplified by family. They assume no wait states or bus contention;
    // elapsed machine time may be higher. Unlisted implemented operations use a stable 2-clock floor.
    private int InstructionCycles(in Cpu80386Decoder decoder)
    {
        var opcode = decoder.Opcode;
        if (opcode < 0x100) return BaseOpcodeCycles[opcode] + _extraCycles;
        if (opcode is >= 0x0F80 and <= 0x0F8F) return 3 + _extraCycles;
        if (opcode == 0x0F00) return decoder.ModRmReg switch { 2 => 20, 3 => 23, 4 => 10, 5 => 15, _ => 2 };
        if (opcode == 0x0F01) return decoder.ModRmReg is 0 or 1 ? 9 : 11;
        if (opcode == 0x0F02) return 15;
        if (opcode == 0x0F03) return 20;
        if (opcode is 0x0F20 or 0x0F21 or 0x0F22 or 0x0F23 or 0x0F24 or 0x0F26)
        {
            var index = decoder.ModRmReg;
            return opcode switch
            {
                0x0F20 => 6,
                0x0F22 => index == 0 ? 10 : index == 2 ? 4 : 5,
                0x0F21 => index is 6 or 7 ? 14 : 22,
                0x0F23 => index is 6 or 7 ? 16 : 22,
                _ => 12
            };
        }
        return 2;
    }
}
