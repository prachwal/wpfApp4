using System.Globalization;
using System.Text;

namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>
/// Compact MOS 6502 disassembler for the live Atari 800/800XL CPU debugger.
/// </summary>
public static class Disassembler6502
{
    private enum AddrMode : byte
    {
        Imp, Acc, Imm, Zp, ZpX, ZpY, Abs, AbsX, AbsY, Ind, IndX, IndY, Rel
    }

    private readonly record struct OpInfo(string Mnemonic, AddrMode Mode);

    private static readonly OpInfo?[] Table = BuildTable();

    public static string Disassemble(
        ushort startPc,
        int instructionCount,
        Func<ushort, byte> readByte,
        ushort currentPc,
        IReadOnlySet<ushort>? breakpoints = null)
    {
        ArgumentNullException.ThrowIfNull(readByte);
        if (instructionCount <= 0)
        {
            return string.Empty;
        }

        StringBuilder sb = new(instructionCount * 36);
        ushort pc = startPc;

        for (int i = 0; i < instructionCount; i++)
        {
            byte opcode = readByte(pc);
            OpInfo info = Table[opcode] ?? new OpInfo("???", AddrMode.Imp);
            int size = GetSize(info.Mode);

            char marker = pc == currentPc ? '>' : (breakpoints?.Contains(pc) == true ? '●' : ' ');
            sb.Append(marker);
            sb.Append(CultureInfo.InvariantCulture, $" ${pc:X4}  ");

            byte b1 = size >= 2 ? readByte(unchecked((ushort)(pc + 1))) : (byte)0;
            byte b2 = size >= 3 ? readByte(unchecked((ushort)(pc + 2))) : (byte)0;

            sb.Append(size switch
            {
                1 => string.Create(CultureInfo.InvariantCulture, $"{opcode:X2}        "),
                2 => string.Create(CultureInfo.InvariantCulture, $"{opcode:X2} {b1:X2}     "),
                _ => string.Create(CultureInfo.InvariantCulture, $"{opcode:X2} {b1:X2} {b2:X2}  "),
            });

            sb.Append(info.Mnemonic);
            string operand = FormatOperand(info.Mode, pc, b1, b2);
            if (!string.IsNullOrEmpty(operand))
            {
                sb.Append(' ').Append(operand);
            }

            sb.AppendLine();
            pc = unchecked((ushort)(pc + size));
        }

        return sb.ToString();
    }

    private static int GetSize(AddrMode mode) => mode switch
    {
        AddrMode.Imp or AddrMode.Acc => 1,
        AddrMode.Imm or AddrMode.Zp or AddrMode.ZpX or AddrMode.ZpY or AddrMode.IndX or AddrMode.IndY or AddrMode.Rel => 2,
        _ => 3,
    };

    private static string FormatOperand(AddrMode mode, ushort pc, byte b1, byte b2)
    {
        ushort word = (ushort)(b1 | (b2 << 8));
        return mode switch
        {
            AddrMode.Imp => string.Empty,
            AddrMode.Acc => "A",
            AddrMode.Imm => string.Create(CultureInfo.InvariantCulture, $"#${b1:X2}"),
            AddrMode.Zp => string.Create(CultureInfo.InvariantCulture, $"${b1:X2}"),
            AddrMode.ZpX => string.Create(CultureInfo.InvariantCulture, $"${b1:X2},X"),
            AddrMode.ZpY => string.Create(CultureInfo.InvariantCulture, $"${b1:X2},Y"),
            AddrMode.Abs => string.Create(CultureInfo.InvariantCulture, $"${word:X4}"),
            AddrMode.AbsX => string.Create(CultureInfo.InvariantCulture, $"${word:X4},X"),
            AddrMode.AbsY => string.Create(CultureInfo.InvariantCulture, $"${word:X4},Y"),
            AddrMode.Ind => string.Create(CultureInfo.InvariantCulture, $"(${word:X4})"),
            AddrMode.IndX => string.Create(CultureInfo.InvariantCulture, $"(${b1:X2},X)"),
            AddrMode.IndY => string.Create(CultureInfo.InvariantCulture, $"(${b1:X2}),Y"),
            AddrMode.Rel => string.Create(CultureInfo.InvariantCulture, $"${unchecked((ushort)(pc + 2 + (sbyte)b1)):X4}"),
            _ => string.Empty,
        };
    }

    private static OpInfo?[] BuildTable()
    {
        OpInfo?[] t = new OpInfo?[256];
        void Set(byte op, string m, AddrMode mode) => t[op] = new OpInfo(m, mode);

        Set(0x00, "BRK", AddrMode.Imp); Set(0x01, "ORA", AddrMode.IndX); Set(0x05, "ORA", AddrMode.Zp); Set(0x06, "ASL", AddrMode.Zp);
        Set(0x08, "PHP", AddrMode.Imp); Set(0x09, "ORA", AddrMode.Imm); Set(0x0A, "ASL", AddrMode.Acc); Set(0x0D, "ORA", AddrMode.Abs); Set(0x0E, "ASL", AddrMode.Abs);
        Set(0x10, "BPL", AddrMode.Rel); Set(0x11, "ORA", AddrMode.IndY); Set(0x15, "ORA", AddrMode.ZpX); Set(0x16, "ASL", AddrMode.ZpX);
        Set(0x18, "CLC", AddrMode.Imp); Set(0x19, "ORA", AddrMode.AbsY); Set(0x1D, "ORA", AddrMode.AbsX); Set(0x1E, "ASL", AddrMode.AbsX);
        Set(0x20, "JSR", AddrMode.Abs); Set(0x21, "AND", AddrMode.IndX); Set(0x24, "BIT", AddrMode.Zp); Set(0x25, "AND", AddrMode.Zp); Set(0x26, "ROL", AddrMode.Zp);
        Set(0x28, "PLP", AddrMode.Imp); Set(0x29, "AND", AddrMode.Imm); Set(0x2A, "ROL", AddrMode.Acc); Set(0x2C, "BIT", AddrMode.Abs); Set(0x2D, "AND", AddrMode.Abs); Set(0x2E, "ROL", AddrMode.Abs);
        Set(0x30, "BMI", AddrMode.Rel); Set(0x31, "AND", AddrMode.IndY); Set(0x35, "AND", AddrMode.ZpX); Set(0x36, "ROL", AddrMode.ZpX);
        Set(0x38, "SEC", AddrMode.Imp); Set(0x39, "AND", AddrMode.AbsY); Set(0x3D, "AND", AddrMode.AbsX); Set(0x3E, "ROL", AddrMode.AbsX);
        Set(0x40, "RTI", AddrMode.Imp); Set(0x41, "EOR", AddrMode.IndX); Set(0x45, "EOR", AddrMode.Zp); Set(0x46, "LSR", AddrMode.Zp);
        Set(0x48, "PHA", AddrMode.Imp); Set(0x49, "EOR", AddrMode.Imm); Set(0x4A, "LSR", AddrMode.Acc); Set(0x4C, "JMP", AddrMode.Abs); Set(0x4D, "EOR", AddrMode.Abs); Set(0x4E, "LSR", AddrMode.Abs);
        Set(0x50, "BVC", AddrMode.Rel); Set(0x51, "EOR", AddrMode.IndY); Set(0x55, "EOR", AddrMode.ZpX); Set(0x56, "LSR", AddrMode.ZpX);
        Set(0x58, "CLI", AddrMode.Imp); Set(0x59, "EOR", AddrMode.AbsY); Set(0x5D, "EOR", AddrMode.AbsX); Set(0x5E, "LSR", AddrMode.AbsX);
        Set(0x60, "RTS", AddrMode.Imp); Set(0x61, "ADC", AddrMode.IndX); Set(0x65, "ADC", AddrMode.Zp); Set(0x66, "ROR", AddrMode.Zp);
        Set(0x68, "PLA", AddrMode.Imp); Set(0x69, "ADC", AddrMode.Imm); Set(0x6A, "ROR", AddrMode.Acc); Set(0x6C, "JMP", AddrMode.Ind); Set(0x6D, "ADC", AddrMode.Abs); Set(0x6E, "ROR", AddrMode.Abs);
        Set(0x70, "BVS", AddrMode.Rel); Set(0x71, "ADC", AddrMode.IndY); Set(0x75, "ADC", AddrMode.ZpX); Set(0x76, "ROR", AddrMode.ZpX);
        Set(0x78, "SEI", AddrMode.Imp); Set(0x79, "ADC", AddrMode.AbsY); Set(0x7D, "ADC", AddrMode.AbsX); Set(0x7E, "ROR", AddrMode.AbsX);
        Set(0x81, "STA", AddrMode.IndX); Set(0x84, "STY", AddrMode.Zp); Set(0x85, "STA", AddrMode.Zp); Set(0x86, "STX", AddrMode.Zp);
        Set(0x88, "DEY", AddrMode.Imp); Set(0x8A, "TXA", AddrMode.Imp); Set(0x8C, "STY", AddrMode.Abs); Set(0x8D, "STA", AddrMode.Abs); Set(0x8E, "STX", AddrMode.Abs);
        Set(0x90, "BCC", AddrMode.Rel); Set(0x91, "STA", AddrMode.IndY); Set(0x94, "STY", AddrMode.ZpX); Set(0x95, "STA", AddrMode.ZpX); Set(0x96, "STX", AddrMode.ZpY);
        Set(0x98, "TYA", AddrMode.Imp); Set(0x99, "STA", AddrMode.AbsY); Set(0x9A, "TXS", AddrMode.Imp); Set(0x9D, "STA", AddrMode.AbsX);
        Set(0xA0, "LDY", AddrMode.Imm); Set(0xA1, "LDA", AddrMode.IndX); Set(0xA2, "LDX", AddrMode.Imm); Set(0xA4, "LDY", AddrMode.Zp); Set(0xA5, "LDA", AddrMode.Zp); Set(0xA6, "LDX", AddrMode.Zp);
        Set(0xA8, "TAY", AddrMode.Imp); Set(0xA9, "LDA", AddrMode.Imm); Set(0xAA, "TAX", AddrMode.Imp); Set(0xAC, "LDY", AddrMode.Abs); Set(0xAD, "LDA", AddrMode.Abs); Set(0xAE, "LDX", AddrMode.Abs);
        Set(0xB0, "BCS", AddrMode.Rel); Set(0xB1, "LDA", AddrMode.IndY); Set(0xB4, "LDY", AddrMode.ZpX); Set(0xB5, "LDA", AddrMode.ZpX); Set(0xB6, "LDX", AddrMode.ZpY);
        Set(0xB8, "CLV", AddrMode.Imp); Set(0xB9, "LDA", AddrMode.AbsY); Set(0xBA, "TSX", AddrMode.Imp); Set(0xBC, "LDY", AddrMode.AbsX); Set(0xBD, "LDA", AddrMode.AbsX); Set(0xBE, "LDX", AddrMode.AbsY);
        Set(0xC0, "CPY", AddrMode.Imm); Set(0xC1, "CMP", AddrMode.IndX); Set(0xC4, "CPY", AddrMode.Zp); Set(0xC5, "CMP", AddrMode.Zp); Set(0xC6, "DEC", AddrMode.Zp);
        Set(0xC8, "INY", AddrMode.Imp); Set(0xC9, "CMP", AddrMode.Imm); Set(0xCA, "DEX", AddrMode.Imp); Set(0xCC, "CPY", AddrMode.Abs); Set(0xCD, "CMP", AddrMode.Abs); Set(0xCE, "DEC", AddrMode.Abs);
        Set(0xD0, "BNE", AddrMode.Rel); Set(0xD1, "CMP", AddrMode.IndY); Set(0xD5, "CMP", AddrMode.ZpX); Set(0xD6, "DEC", AddrMode.ZpX);
        Set(0xD8, "CLD", AddrMode.Imp); Set(0xD9, "CMP", AddrMode.AbsY); Set(0xDD, "CMP", AddrMode.AbsX); Set(0xDE, "DEC", AddrMode.AbsX);
        Set(0xE0, "CPX", AddrMode.Imm); Set(0xE1, "SBC", AddrMode.IndX); Set(0xE4, "CPX", AddrMode.Zp); Set(0xE5, "SBC", AddrMode.Zp); Set(0xE6, "INC", AddrMode.Zp);
        Set(0xE8, "INX", AddrMode.Imp); Set(0xE9, "SBC", AddrMode.Imm); Set(0xEA, "NOP", AddrMode.Imp); Set(0xEC, "CPX", AddrMode.Abs); Set(0xED, "SBC", AddrMode.Abs); Set(0xEE, "INC", AddrMode.Abs);
        Set(0xF0, "BEQ", AddrMode.Rel); Set(0xF1, "SBC", AddrMode.IndY); Set(0xF5, "SBC", AddrMode.ZpX); Set(0xF6, "INC", AddrMode.ZpX);
        Set(0xF8, "SED", AddrMode.Imp); Set(0xF9, "SBC", AddrMode.AbsY); Set(0xFD, "SBC", AddrMode.AbsX); Set(0xFE, "INC", AddrMode.AbsX);
        return t;
    }
}
