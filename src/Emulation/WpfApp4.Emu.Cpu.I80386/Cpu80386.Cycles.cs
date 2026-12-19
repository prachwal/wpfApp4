namespace WpfApp4.Emu.Cpu.I80386;

public sealed partial class Cpu80386
{
    private static readonly byte[] BaseOpcodeCycles = CreateBaseOpcodeCycles();
    private static readonly byte[] BaseOpcodeCycles486 = CreateBaseOpcodeCycles486();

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
        table[0xCC] = 33;
        table[0xCD] = 37;
        table[0xCE] = 3;
        table[0xCF] = 32;
        table[0xD7] = 11;
        table[0xE8] = table[0xE9] = table[0xEB] = 7;
        table[0xEA] = 11;
        return table;
    }

    private static byte[] CreateBaseOpcodeCycles486()
    {
        var table = new byte[256];
        Array.Fill(table, (byte)1);
        table[0x9A] = 13;
        table[0x9B] = 3;
        table[0xA4] = table[0xA5] = table[0xAA] = table[0xAB] = 5;
        table[0xA6] = table[0xA7] = table[0xAC] = table[0xAD] = table[0xAE] = table[0xAF] = 5;
        table[0xC2] = 5;
        table[0xC3] = 5;
        table[0xCA] = table[0xCB] = 8;
        table[0xCC] = 26;
        table[0xCD] = 30;
        table[0xCE] = 3;
        table[0xCF] = 15;
        table[0xD7] = 4;
        table[0xE8] = 3;
        table[0xE9] = table[0xEB] = 1;
        table[0xEA] = 11;
        return table;
    }

    // PRM 1986 base clocks, simplified by family. They assume no wait states or bus contention;
    // elapsed machine time may be higher. Unlisted implemented operations use a stable 2-clock floor.
    private int InstructionCycles(in Cpu80386Decoder decoder)
    {
        var opcode = decoder.Opcode;
        if (opcode < 0x100) return _baseOpcodeCycles[opcode] + _extraCycles;
        if (opcode is >= 0x0F80 and <= 0x0F8F) return (_is486 ? 1 : 3) + _extraCycles;
        if (_is486)
        {
            if (opcode is >= 0x0FC8 and <= 0x0FCF) return 1;
            if (opcode is 0x0FC0 or 0x0FC1) return (decoder.ModRmByte >> 6) == 3 ? 3 : 4;
            // Intel486 DX data sheet, table 10.1: cache-hit memory timing is equal/not equal.
            // https://bitsavers.trailing-edge.com/components/intel/80486/486DX_Data_Sheet_Oct92.pdf#page=153
            if (opcode is 0x0FB0 or 0x0FB1)
                return (decoder.ModRmByte >> 6) == 3 ? 6 : State.GetZeroFlag() ? 7 : 10;
            if (opcode == 0x0F08) return 15;
            if (opcode == 0x0F09) return 5;
            if (opcode == 0x0FA2) return 14;
            if (opcode == 0x0F01 && decoder.ModRmReg == 7) return 12;
        }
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
