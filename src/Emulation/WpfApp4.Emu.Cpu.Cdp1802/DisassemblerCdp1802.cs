using System.Globalization;
using System.Text;

namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>
/// Disassembler for the base CDP1802 instruction set. Opcode <c>0x68</c> is undefined in the base model
/// (the core traps it; the AC variants reuse it as an extension prefix) and is rendered as UNDEF.
/// </summary>
public static class DisassemblerCdp1802
{
    private static readonly string[] ShortBranches =
    [
        "BR", "BQ", "BZ", "BDF", "B1", "B2", "B3", "B4", "SKP", "BNQ", "BNZ", "BNF", "BN1", "BN2", "BN3", "BN4",
    ];

    private static readonly string[] LongBranches = ["LBR", "LBQ", "LBZ", "LBDF"];
    private static readonly string[] NegatedLongBranches = ["LBNQ", "LBNZ", "LBNF"];

    /// <summary>
    /// Disassembles a single CDP1802 instruction at <paramref name="address"/>.
    /// </summary>
    /// <param name="readByte">Memory reader callback.</param>
    /// <param name="address">Instruction start address.</param>
    /// <param name="length">Decoded instruction length in bytes (1..3).</param>
    /// <returns>The formatted mnemonic string.</returns>
    public static string DisassembleInstruction(Func<ushort, byte> readByte, ushort address, out int length)
    {
        ArgumentNullException.ThrowIfNull(readByte);

        byte op0 = readByte(address);
        int low = op0 & 0x0F;

        // Short branches (0x30-0x3F): target = current page of the byte after the instruction, low byte = operand.
        if (op0 is >= 0x30 and <= 0x3F)
        {
            byte operand = readByte(unchecked((ushort)(address + 1)));
            length = 2;
            if (op0 == 0x38) // SKP ignores the next byte; show it as the skipped target.
            {
                return string.Create(CultureInfo.InvariantCulture, $"SKP ${operand:X2}");
            }

            ushort target = (ushort)(((address + 2) & 0xFF00) | operand);
            return string.Create(CultureInfo.InvariantCulture, $"{ShortBranches[low]} ${target:X4}");
        }

        // Long branches (0xC0-0xC3) and their negated forms (0xC9-0xCB).
        if (op0 is >= 0xC0 and <= 0xC3 or >= 0xC9 and <= 0xCB)
        {
            ushort target = (ushort)(readByte(unchecked((ushort)(address + 1))) << 8 | readByte(unchecked((ushort)(address + 2))));
            length = 3;
            string name = op0 <= 0xC3 ? LongBranches[op0 - 0xC0] : NegatedLongBranches[op0 - 0xC9];
            return string.Create(CultureInfo.InvariantCulture, $"{name} ${target:X4}");
        }

        length = 1;
        string operand8 = string.Empty;
        if (op0 is 0x7C or 0x7D or 0x7F or >= 0xF8 and <= 0xFD or 0xFF)
        {
            operand8 = string.Create(CultureInfo.InvariantCulture, $"#${readByte(unchecked((ushort)(address + 1))):X2}");
            length = 2;
        }

        return op0 switch
        {
            0x00 => "IDL",
            0x68 => "UNDEF",
            >= 0x01 and <= 0x0F => $"LDN R{low}",
            >= 0x10 and <= 0x1F => $"INC R{low}",
            >= 0x20 and <= 0x2F => $"DEC R{low}",
            >= 0x40 and <= 0x4F => $"LDA R{low}",
            >= 0x50 and <= 0x5F => $"STR R{low}",
            0x60 => "IRX",
            >= 0x61 and <= 0x67 => $"OUT {low}",
            >= 0x69 and <= 0x6F => $"INP {low}",
            0x70 => "RET",
            0x71 => "DIS",
            0x72 => "LDXA",
            0x73 => "STXD",
            0x74 => "ADC",
            0x75 => "SDB",
            0x76 => "SHRC",
            0x77 => "SMB",
            0x78 => "SAV",
            0x79 => "MARK",
            0x7A => "REQ",
            0x7B => "SEQ",
            0x7C => $"ADCI {operand8}",
            0x7D => $"SDBI {operand8}",
            0x7E => "SHLC",
            0x7F => $"SMBI {operand8}",
            >= 0x80 and <= 0x8F => $"GLO R{low}",
            >= 0x90 and <= 0x9F => $"GHI R{low}",
            >= 0xA0 and <= 0xAF => $"PLO R{low}",
            >= 0xB0 and <= 0xBF => $"PHI R{low}",
            0xC4 => "NOP",
            0xC5 => "LSNQ",
            0xC6 => "LSNZ",
            0xC7 => "LSNF",
            0xC8 => "LSKP",
            0xCC => "LSNIE",
            0xCD => "LSIE",
            0xCE => "LSZ",
            0xCF => "LSDF",
            >= 0xD0 and <= 0xDF => $"SEP R{low}",
            >= 0xE0 and <= 0xEF => $"SEX R{low}",
            0xF0 => "LDX",
            0xF1 => "OR",
            0xF2 => "AND",
            0xF3 => "XOR",
            0xF4 => "ADD",
            0xF5 => "SD",
            0xF6 => "SHR",
            0xF7 => "SM",
            0xF8 => $"LDI {operand8}",
            0xF9 => $"ORI {operand8}",
            0xFA => $"ANI {operand8}",
            0xFB => $"XRI {operand8}",
            0xFC => $"ADI {operand8}",
            0xFD => $"SDI {operand8}",
            0xFE => "SHL",
            0xFF => $"SMI {operand8}",
            _ => throw new InvalidOperationException($"The base CDP1802 model has no opcode 0x{op0:X2}."),
        };
    }

    /// <summary>
    /// Disassembles <paramref name="instructionCount"/> consecutive CDP1802 instructions starting at <paramref name="startAddress"/>.
    /// </summary>
    /// <param name="readByte">Memory reader callback.</param>
    /// <param name="startAddress">Start address of disassembly.</param>
    /// <param name="instructionCount">Number of instructions to disassemble.</param>
    /// <returns>Formatted multi-line disassembly output separated by <see cref="Environment.NewLine"/>.</returns>
    public static string Disassemble(Func<ushort, byte> readByte, ushort startAddress, int instructionCount)
    {
        ArgumentNullException.ThrowIfNull(readByte);
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);

        if (instructionCount == 0)
        {
            return string.Empty;
        }

        StringBuilder sb = new(instructionCount * 40);
        ushort currentAddress = startAddress;

        for (int i = 0; i < instructionCount; i++)
        {
            string mnemonic = DisassembleInstruction(readByte, currentAddress, out int length);
            string hexBytes = FormatBytes(readByte, currentAddress, length);

            if (i > 0)
            {
                sb.Append(Environment.NewLine);
            }

            sb.AppendFormat(CultureInfo.InvariantCulture, "${0:X4}: {1,-12}{2}", currentAddress, hexBytes, mnemonic);
            currentAddress = unchecked((ushort)(currentAddress + length));
        }

        return sb.ToString();
    }

    private static string FormatBytes(Func<ushort, byte> readByte, ushort address, int length)
    {
        StringBuilder sb = new(length * 3);
        for (int i = 0; i < length; i++)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture, "{0:X2} ", readByte(unchecked((ushort)(address + i))));
        }

        return sb.ToString().TrimEnd();
    }
}
