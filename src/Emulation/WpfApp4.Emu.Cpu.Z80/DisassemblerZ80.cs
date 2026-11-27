using System.Globalization;
using System.Text;

namespace WpfApp4.Emu.Cpu.Z80;

/// <summary>
/// Disassembler for the Zilog Z80 instruction set (including undocumented ED/IX/IY/DDCB/FDCB opcodes).
/// </summary>
public static class DisassemblerZ80
{
    private static readonly string[] Registers8 = ["B", "C", "D", "E", "H", "L", "(HL)", "A"];
    private static readonly string[] Registers16Sp = ["BC", "DE", "HL", "SP"];
    private static readonly string[] Registers16Af = ["BC", "DE", "HL", "AF"];
    private static readonly string[] Conditions = ["NZ", "Z", "NC", "C", "PO", "PE", "P", "M"];
    private static readonly string[] AluPrefixes = ["ADD A,", "ADC A,", "SUB ", "SBC A,", "AND ", "XOR ", "OR ", "CP "];
    private static readonly string[] CbOperations = ["RLC", "RRC", "RL", "RR", "SLA", "SRA", "SLL", "SRL"];

    /// <summary>
    /// Disassembles a single Z80 instruction at <paramref name="address"/>.
    /// </summary>
    /// <param name="readByte">Memory reader callback.</param>
    /// <param name="address">Instruction start address.</param>
    /// <param name="length">Decoded instruction length in bytes (1..4).</param>
    /// <returns>The formatted mnemonic string.</returns>
    public static string DisassembleInstruction(Func<ushort, byte> readByte, ushort address, out int length)
    {
        ArgumentNullException.ThrowIfNull(readByte);

        byte op0 = readByte(address);
        return op0 switch
        {
            0xCB => DisassembleCb(readByte, address, out length),
            0xED => DisassembleEd(readByte, address, out length),
            0xDD => DisassembleIndexed(readByte, address, "IX", out length),
            0xFD => DisassembleIndexed(readByte, address, "IY", out length),
            _ => DisassembleBase(readByte, address, 0, op0, indexReg: null, out length),
        };
    }

    /// <summary>
    /// Disassembles <paramref name="instructionCount"/> consecutive Z80 instructions starting at <paramref name="startAddress"/>.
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

    private static string DisassembleCb(Func<ushort, byte> readByte, ushort address, out int length)
    {
        byte op = ReadByteAt(readByte, address, 1);
        length = 2;

        int group = op >> 6;
        int y = (op >> 3) & 7;
        int z = op & 7;
        string target = Registers8[z];

        return group switch
        {
            0 => string.Create(CultureInfo.InvariantCulture, $"{CbOperations[y]} {target}"),
            1 => string.Create(CultureInfo.InvariantCulture, $"BIT {y},{target}"),
            2 => string.Create(CultureInfo.InvariantCulture, $"RES {y},{target}"),
            _ => string.Create(CultureInfo.InvariantCulture, $"SET {y},{target}"),
        };
    }

    private static string DisassembleIndexed(
        Func<ushort, byte> readByte,
        ushort address,
        string indexReg,
        out int length)
    {
        byte op1 = ReadByteAt(readByte, address, 1);

        if (op1 == 0xCB)
        {
            return DisassembleIndexedCb(readByte, address, indexReg, out length);
        }

        if (op1 is 0xDD or 0xFD or 0xED)
        {
            // Redundant index prefix before another prefix byte: emit 1-byte NOP to stay within 1..4 bytes.
            length = 1;
            return "NOP";
        }

        string mnemonic = DisassembleBase(readByte, address, prefixOffset: 1, op1, indexReg, out int baseLength);
        length = 1 + baseLength;
        return mnemonic;
    }

    private static string DisassembleIndexedCb(
        Func<ushort, byte> readByte,
        ushort address,
        string indexReg,
        out int length)
    {
        byte disp = ReadByteAt(readByte, address, 2);
        byte op = ReadByteAt(readByte, address, 3);
        length = 4;

        string operand = FormatIndexedOperand(indexReg, disp);
        int group = op >> 6;
        int y = (op >> 3) & 7;
        int z = op & 7;

        if (group == 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"BIT {y},{operand}");
        }

        string opText = group switch
        {
            0 => string.Create(CultureInfo.InvariantCulture, $"{CbOperations[y]} {operand}"),
            2 => string.Create(CultureInfo.InvariantCulture, $"RES {y},{operand}"),
            _ => string.Create(CultureInfo.InvariantCulture, $"SET {y},{operand}"),
        };

        if (z != 6)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{opText},{Registers8[z]}");
        }

        return opText;
    }

    private static string DisassembleEd(Func<ushort, byte> readByte, ushort address, out int length)
    {
        byte op = ReadByteAt(readByte, address, 1);
        length = 2;

        if ((op & 0xC7) == 0x40)
        {
            int regIndex = (op >> 3) & 7;
            return regIndex == 6
                ? "IN F,(C)"
                : string.Create(CultureInfo.InvariantCulture, $"IN {Registers8[regIndex]},(C)");
        }

        if ((op & 0xC7) == 0x41)
        {
            int regIndex = (op >> 3) & 7;
            string src = regIndex == 6 ? "0" : Registers8[regIndex];
            return string.Create(CultureInfo.InvariantCulture, $"OUT (C),{src}");
        }

        if ((op & 0xCF) == 0x42)
        {
            return string.Create(CultureInfo.InvariantCulture, $"SBC HL,{Registers16Sp[(op >> 4) & 3]}");
        }

        if ((op & 0xCF) == 0x4A)
        {
            return string.Create(CultureInfo.InvariantCulture, $"ADC HL,{Registers16Sp[(op >> 4) & 3]}");
        }

        if ((op & 0xCF) == 0x43)
        {
            ushort nn = ReadWordAt(readByte, address, 2);
            length = 4;
            return string.Create(CultureInfo.InvariantCulture, $"LD (${nn:X4}),{Registers16Sp[(op >> 4) & 3]}");
        }

        if ((op & 0xCF) == 0x4B)
        {
            ushort nn = ReadWordAt(readByte, address, 2);
            length = 4;
            return string.Create(CultureInfo.InvariantCulture, $"LD {Registers16Sp[(op >> 4) & 3]},(${nn:X4})");
        }

        if ((op & 0xC7) == 0x44)
        {
            return "NEG";
        }

        if ((op & 0xC7) == 0x45)
        {
            return op == 0x4D ? "RETI" : "RETN";
        }

        return op switch
        {
            0x46 or 0x4E or 0x66 or 0x6E => "IM 0",
            0x56 or 0x76 => "IM 1",
            0x5E or 0x7E => "IM 2",
            0x47 => "LD I,A",
            0x4F => "LD R,A",
            0x57 => "LD A,I",
            0x5F => "LD A,R",
            0x67 => "RRD",
            0x6F => "RLD",
            0xA0 => "LDI",
            0xA1 => "CPI",
            0xA2 => "INI",
            0xA3 => "OUTI",
            0xA8 => "LDD",
            0xA9 => "CPD",
            0xAA => "IND",
            0xAB => "OUTD",
            0xB0 => "LDIR",
            0xB1 => "CPIR",
            0xB2 => "INIR",
            0xB3 => "OTIR",
            0xB8 => "LDDR",
            0xB9 => "CPDR",
            0xBA => "INDR",
            0xBB => "OTDR",
            _ => "NOP",
        };
    }

    private static string DisassembleBase(
        Func<ushort, byte> readByte,
        ushort address,
        int prefixOffset,
        byte op,
        string? indexReg,
        out int length)
    {
        int x = op >> 6;
        int y = (op >> 3) & 7;
        int z = op & 7;
        int p = y >> 1;
        int q = y & 1;

        switch (x)
        {
            case 0:
                return DisassembleQuarter0(readByte, address, prefixOffset, op, y, z, p, q, indexReg, out length);

            case 1:
                if (op == 0x76)
                {
                    length = 1;
                    return "HALT";
                }

                if (indexReg is not null && (y == 6 || z == 6))
                {
                    byte disp = ReadByteAt(readByte, address, prefixOffset + 1);
                    length = 2;
                    string indexed = FormatIndexedOperand(indexReg, disp);
                    string dst = y == 6 ? indexed : Registers8[y];
                    string src = z == 6 ? indexed : Registers8[z];
                    return string.Create(CultureInfo.InvariantCulture, $"LD {dst},{src}");
                }

                length = 1;
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"LD {FormatByteReg(y, indexReg)},{FormatByteReg(z, indexReg)}");

            case 2:
                if (indexReg is not null && z == 6)
                {
                    byte disp = ReadByteAt(readByte, address, prefixOffset + 1);
                    length = 2;
                    return string.Create(CultureInfo.InvariantCulture, $"{AluPrefixes[y]}{FormatIndexedOperand(indexReg, disp)}");
                }

                length = 1;
                return string.Create(CultureInfo.InvariantCulture, $"{AluPrefixes[y]}{FormatByteReg(z, indexReg)}");

            default:
                return DisassembleQuarter3(readByte, address, prefixOffset, op, y, z, p, q, indexReg, out length);
        }
    }

    private static string DisassembleQuarter0(
        Func<ushort, byte> readByte,
        ushort address,
        int prefixOffset,
        byte op,
        int y,
        int z,
        int p,
        int q,
        string? indexReg,
        out int length)
    {
        switch (z)
        {
            case 0:
                switch (y)
                {
                    case 0:
                        length = 1;
                        return "NOP";
                    case 1:
                        length = 1;
                        return "EX AF,AF'";
                    case 2:
                    {
                        byte disp = ReadByteAt(readByte, address, prefixOffset + 1);
                        length = 2;
                        ushort target = ComputeRelativeTarget(address, prefixOffset, disp);
                        return string.Create(CultureInfo.InvariantCulture, $"DJNZ ${target:X4}");
                    }
                    case 3:
                    {
                        byte disp = ReadByteAt(readByte, address, prefixOffset + 1);
                        length = 2;
                        ushort target = ComputeRelativeTarget(address, prefixOffset, disp);
                        return string.Create(CultureInfo.InvariantCulture, $"JR ${target:X4}");
                    }
                    default:
                    {
                        byte disp = ReadByteAt(readByte, address, prefixOffset + 1);
                        length = 2;
                        ushort target = ComputeRelativeTarget(address, prefixOffset, disp);
                        return string.Create(CultureInfo.InvariantCulture, $"JR {Conditions[y - 4]},${target:X4}");
                    }
                }

            case 1:
                if (q == 0)
                {
                    ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                    length = 3;
                    return string.Create(CultureInfo.InvariantCulture, $"LD {FormatPairSp(p, indexReg)},${nn:X4}");
                }

                length = 1;
                return string.Create(CultureInfo.InvariantCulture, $"ADD {indexReg ?? "HL"},{FormatPairSp(p, indexReg)}");

            case 2:
                switch (y)
                {
                    case 0:
                        length = 1;
                        return "LD (BC),A";
                    case 1:
                        length = 1;
                        return "LD A,(BC)";
                    case 2:
                        length = 1;
                        return "LD (DE),A";
                    case 3:
                        length = 1;
                        return "LD A,(DE)";
                    case 4:
                    {
                        ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                        length = 3;
                        return string.Create(CultureInfo.InvariantCulture, $"LD (${nn:X4}),{indexReg ?? "HL"}");
                    }
                    case 5:
                    {
                        ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                        length = 3;
                        return string.Create(CultureInfo.InvariantCulture, $"LD {indexReg ?? "HL"},(${nn:X4})");
                    }
                    case 6:
                    {
                        ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                        length = 3;
                        return string.Create(CultureInfo.InvariantCulture, $"LD (${nn:X4}),A");
                    }
                    default:
                    {
                        ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                        length = 3;
                        return string.Create(CultureInfo.InvariantCulture, $"LD A,(${nn:X4})");
                    }
                }

            case 3:
                length = 1;
                return q == 0
                    ? string.Create(CultureInfo.InvariantCulture, $"INC {FormatPairSp(p, indexReg)}")
                    : string.Create(CultureInfo.InvariantCulture, $"DEC {FormatPairSp(p, indexReg)}");

            case 4:
            case 5:
            {
                string mnemonic = z == 4 ? "INC" : "DEC";
                if (indexReg is not null && y == 6)
                {
                    byte disp = ReadByteAt(readByte, address, prefixOffset + 1);
                    length = 2;
                    return string.Create(CultureInfo.InvariantCulture, $"{mnemonic} {FormatIndexedOperand(indexReg, disp)}");
                }

                length = 1;
                return string.Create(CultureInfo.InvariantCulture, $"{mnemonic} {FormatByteReg(y, indexReg)}");
            }

            case 6:
                if (indexReg is not null && y == 6)
                {
                    byte disp = ReadByteAt(readByte, address, prefixOffset + 1);
                    byte imm = ReadByteAt(readByte, address, prefixOffset + 2);
                    length = 3;
                    return string.Create(CultureInfo.InvariantCulture, $"LD {FormatIndexedOperand(indexReg, disp)},${imm:X2}");
                }
                else
                {
                    byte imm = ReadByteAt(readByte, address, prefixOffset + 1);
                    length = 2;
                    return string.Create(CultureInfo.InvariantCulture, $"LD {FormatByteReg(y, indexReg)},${imm:X2}");
                }

            default:
                length = 1;
                return op switch
                {
                    0x07 => "RLCA",
                    0x0F => "RRCA",
                    0x17 => "RLA",
                    0x1F => "RRA",
                    0x27 => "DAA",
                    0x2F => "CPL",
                    0x37 => "SCF",
                    _ => "CCF",
                };
        }
    }

    private static string DisassembleQuarter3(
        Func<ushort, byte> readByte,
        ushort address,
        int prefixOffset,
        byte op,
        int y,
        int z,
        int p,
        int q,
        string? indexReg,
        out int length)
    {
        switch (z)
        {
            case 0:
                length = 1;
                return string.Create(CultureInfo.InvariantCulture, $"RET {Conditions[y]}");

            case 1:
                if (q == 0)
                {
                    length = 1;
                    return string.Create(CultureInfo.InvariantCulture, $"POP {FormatPairAf(p, indexReg)}");
                }

                length = 1;
                return p switch
                {
                    0 => "RET",
                    1 => "EXX",
                    2 => string.Create(CultureInfo.InvariantCulture, $"JP ({indexReg ?? "HL"})"),
                    _ => string.Create(CultureInfo.InvariantCulture, $"LD SP,{indexReg ?? "HL"}"),
                };

            case 2:
            {
                ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                length = 3;
                return string.Create(CultureInfo.InvariantCulture, $"JP {Conditions[y]},${nn:X4}");
            }

            case 3:
                switch (y)
                {
                    case 0:
                    {
                        ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                        length = 3;
                        return string.Create(CultureInfo.InvariantCulture, $"JP ${nn:X4}");
                    }
                    case 2:
                    {
                        byte port = ReadByteAt(readByte, address, prefixOffset + 1);
                        length = 2;
                        return string.Create(CultureInfo.InvariantCulture, $"OUT (${port:X2}),A");
                    }
                    case 3:
                    {
                        byte port = ReadByteAt(readByte, address, prefixOffset + 1);
                        length = 2;
                        return string.Create(CultureInfo.InvariantCulture, $"IN A,(${port:X2})");
                    }
                    case 4:
                        length = 1;
                        return string.Create(CultureInfo.InvariantCulture, $"EX (SP),{indexReg ?? "HL"}");
                    case 5:
                        length = 1;
                        return "EX DE,HL";
                    case 6:
                        length = 1;
                        return "DI";
                    default:
                        length = 1;
                        return "EI";
                }

            case 4:
            {
                ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                length = 3;
                return string.Create(CultureInfo.InvariantCulture, $"CALL {Conditions[y]},${nn:X4}");
            }

            case 5:
                if (q == 0)
                {
                    length = 1;
                    return string.Create(CultureInfo.InvariantCulture, $"PUSH {FormatPairAf(p, indexReg)}");
                }

                {
                    ushort nn = ReadWordAt(readByte, address, prefixOffset + 1);
                    length = 3;
                    return string.Create(CultureInfo.InvariantCulture, $"CALL ${nn:X4}");
                }

            case 6:
            {
                byte imm = ReadByteAt(readByte, address, prefixOffset + 1);
                length = 2;
                return string.Create(CultureInfo.InvariantCulture, $"{AluPrefixes[y]}${imm:X2}");
            }

            default:
                length = 1;
                return string.Create(CultureInfo.InvariantCulture, $"RST ${(y * 8):X2}");
        }
    }

    private static string FormatByteReg(int regIndex, string? indexReg)
    {
        if (indexReg is not null)
        {
            if (regIndex == 4)
            {
                return indexReg == "IX" ? "IXH" : "IYH";
            }

            if (regIndex == 5)
            {
                return indexReg == "IX" ? "IXL" : "IYL";
            }
        }

        return Registers8[regIndex];
    }

    private static string FormatPairSp(int pairIndex, string? indexReg) =>
        pairIndex == 2 && indexReg is not null ? indexReg : Registers16Sp[pairIndex];

    private static string FormatPairAf(int pairIndex, string? indexReg) =>
        pairIndex == 2 && indexReg is not null ? indexReg : Registers16Af[pairIndex];

    private static string FormatIndexedOperand(string indexReg, byte disp)
    {
        sbyte signed = (sbyte)disp;
        return signed >= 0
            ? string.Create(CultureInfo.InvariantCulture, $"({indexReg}+${signed:X2})")
            : string.Create(CultureInfo.InvariantCulture, $"({indexReg}-${-(int)signed:X2})");
    }

    private static ushort ComputeRelativeTarget(ushort address, int prefixOffset, byte disp) =>
        unchecked((ushort)(address + prefixOffset + 2 + (sbyte)disp));

    private static byte ReadByteAt(Func<ushort, byte> readByte, ushort address, int offset) =>
        readByte(unchecked((ushort)(address + offset)));

    private static ushort ReadWordAt(Func<ushort, byte> readByte, ushort address, int offset)
    {
        byte lo = ReadByteAt(readByte, address, offset);
        byte hi = ReadByteAt(readByte, address, offset + 1);
        return (ushort)(lo | (hi << 8));
    }

    private static string FormatBytes(Func<ushort, byte> readByte, ushort address, int length)
    {
        return length switch
        {
            1 => string.Create(CultureInfo.InvariantCulture, $"{ReadByteAt(readByte, address, 0):X2}"),
            2 => string.Create(
                CultureInfo.InvariantCulture,
                $"{ReadByteAt(readByte, address, 0):X2} {ReadByteAt(readByte, address, 1):X2}"),
            3 => string.Create(
                CultureInfo.InvariantCulture,
                $"{ReadByteAt(readByte, address, 0):X2} {ReadByteAt(readByte, address, 1):X2} {ReadByteAt(readByte, address, 2):X2}"),
            _ => string.Create(
                CultureInfo.InvariantCulture,
                $"{ReadByteAt(readByte, address, 0):X2} {ReadByteAt(readByte, address, 1):X2} {ReadByteAt(readByte, address, 2):X2} {ReadByteAt(readByte, address, 3):X2}"),
        };
    }
}
