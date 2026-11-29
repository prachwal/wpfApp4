using System.Globalization;
using System.Text;

namespace WpfApp4.Emu.Cpu.M6809;

/// <summary>Deasembler MC6809 według MC6809 Programming Manual, z listingiem w układzie deasemblera 6502.</summary>
public static class Disassembler6809
{
    private enum Mode { None, Inherent, Immediate8, Immediate16, Direct, Indexed, Extended, Relative8, Relative16, Registers, PushS, PushU }

    private readonly record struct Op(string Mnemonic, Mode Mode);

    // Przed tablicami kodów: budują się z nich przy inicjalizacji.
    private static readonly string[] Branches = ["RA", "RN", "HI", "LS", "CC", "CS", "NE", "EQ", "VC", "VS", "PL", "MI", "GE", "LT", "GT", "LE"];
    private static readonly string[] TransferRegisters = ["D", "X", "Y", "U", "S", "PC", "?", "?", "A", "B", "CC", "DP", "?", "?", "?", "?"];
    private static readonly Op[] Page1 = BuildPage1();
    private static readonly Op[] Page2 = BuildPage2();
    private static readonly Op[] Page3 = BuildPage3();

    public static string Disassemble(
        ushort startPc, int instructionCount, Func<ushort, byte> readByte, ushort currentPc, IReadOnlySet<ushort>? breakpoints = null)
    {
        ArgumentNullException.ThrowIfNull(readByte);
        StringBuilder listing = new();
        var pc = startPc;
        for (var i = 0; i < instructionCount; i++)
        {
            var (text, length) = Decode(pc, readByte);
            var marker = pc == currentPc ? '>' : breakpoints?.Contains(pc) == true ? '●' : ' ';
            var bytes = string.Join(' ', Enumerable.Range(0, length).Select(offset => readByte((ushort)(pc + offset)).ToString("X2", CultureInfo.InvariantCulture)));
            _ = listing.AppendLine(CultureInfo.InvariantCulture, $"{marker} ${pc:X4}  {bytes,-15} {text}");
            pc = (ushort)(pc + length);
        }

        return listing.ToString();
    }

    /// <summary>Jedna instrukcja pod <paramref name="pc"/>: tekst i długość w bajtach. Nieznany kod to „???” o długości 1.</summary>
    public static (string Text, int Length) Decode(ushort pc, Func<ushort, byte> readByte)
    {
        ArgumentNullException.ThrowIfNull(readByte);
        var next = pc;
        byte Fetch() => readByte(next++);
        ushort Fetch16()
        {
            var high = Fetch();
            return (ushort)((high << 8) | Fetch());
        }

        var opcode = Fetch();
        var op = opcode switch { 0x10 => Page2[Fetch()], 0x11 => Page3[Fetch()], _ => Page1[opcode] };
        if (op.Mode == Mode.None) return ("???", 1);

        string? operand;
        switch (op.Mode)
        {
            case Mode.Immediate8: operand = $"#${Fetch():X2}"; break;
            case Mode.Immediate16: operand = $"#${Fetch16():X4}"; break;
            case Mode.Direct: operand = $"<${Fetch():X2}"; break;
            case Mode.Extended: operand = $"${Fetch16():X4}"; break;
            case Mode.Relative8:
                {
                    var offset = (sbyte)Fetch();
                    operand = $"${(ushort)(next + offset):X4}";
                    break;
                }

            case Mode.Relative16:
                {
                    var offset = Fetch16();
                    operand = $"${(ushort)(next + offset):X4}";
                    break;
                }

            case Mode.Registers:
                {
                    var post = Fetch();
                    operand = $"{TransferRegisters[post >> 4]},{TransferRegisters[post & 15]}";
                    break;
                }

            case Mode.PushS or Mode.PushU:
                operand = RegisterList(Fetch(), op.Mode == Mode.PushS ? "U" : "S");
                break;
            case Mode.Indexed:
                {
                    var post = Fetch();
                    var register = "XYUS"[(post >> 5) & 3];
                    if ((post & 0x80) == 0)
                    {
                        var offset = (post & 0x10) != 0 ? (post & 0x1F) - 32 : post & 0x1F;
                        operand = string.Create(CultureInfo.InvariantCulture, $"{offset},{register}");
                        break;
                    }

                    operand = (post & 0x0F) switch
                    {
                        0x0 => $",{register}+",
                        0x1 => $",{register}++",
                        0x2 => $",-{register}",
                        0x3 => $",--{register}",
                        0x4 => $",{register}",
                        0x5 => $"B,{register}",
                        0x6 => $"A,{register}",
                        0x8 => $"{Signed((sbyte)Fetch(), "X2")},{register}",
                        0x9 => $"{Signed((short)Fetch16(), "X4")},{register}",
                        0xB => $"D,{register}",
                        0xC => ProgramRelative((sbyte)Fetch()),
                        0xD => ProgramRelative((short)Fetch16()),
                        0xF => $"${Fetch16():X4}",
                        _ => null,
                    };
                    if (operand is null) return ("???", 1);
                    if ((post & 0x10) != 0) operand = $"[{operand}]";
                    break;
                }

            default:
                operand = string.Empty;
                break;
        }

        return (operand.Length == 0 ? op.Mnemonic : $"{op.Mnemonic} {operand}", (ushort)(next - pc));

        string ProgramRelative(int offset) => $"${(ushort)(next + offset):X4},PCR";
    }

    private static string Signed(int value, string format) =>
        (value < 0 ? "-$" : "$") + Math.Abs(value).ToString(format, CultureInfo.InvariantCulture);

    // Bity maski od najstarszego: PC, drugi wskaźnik stosu, Y, X, DP, B, A, CC.
    private static string RegisterList(byte mask, string otherStack)
    {
        string[] names = ["PC", otherStack, "Y", "X", "DP", "B", "A", "CC"];
        return string.Join(',', names.Where((_, index) => (mask & (0x80 >> index)) != 0));
    }

    private static Op[] BuildPage1()
    {
        var table = new Op[256];

        // Operacje jednoargumentowe: bezpośrednie (0x), na A (4x), na B (5x), indeksowane (6x) i rozszerzone (7x).
        string?[] unary = ["NEG", null, null, "COM", "LSR", null, "ROR", "ASR", "ASL", "ROL", "DEC", null, "INC", "TST", "JMP", "CLR"];
        for (var low = 0; low < 16; low++)
        {
            if (unary[low] is not { } name) continue;
            table[low] = new(name, Mode.Direct);
            table[0x60 + low] = new(name, Mode.Indexed);
            table[0x70 + low] = new(name, Mode.Extended);
            if (name == "JMP") continue;
            table[0x40 + low] = new(name + "A", Mode.Inherent);
            table[0x50 + low] = new(name + "B", Mode.Inherent);
        }

        for (var condition = 0; condition < 16; condition++) table[0x20 + condition] = new("B" + Branches[condition], Mode.Relative8);
        table[0x12] = new("NOP", Mode.Inherent);
        table[0x13] = new("SYNC", Mode.Inherent);
        table[0x16] = new("LBRA", Mode.Relative16);
        table[0x17] = new("LBSR", Mode.Relative16);
        table[0x19] = new("DAA", Mode.Inherent);
        table[0x1A] = new("ORCC", Mode.Immediate8);
        table[0x1C] = new("ANDCC", Mode.Immediate8);
        table[0x1D] = new("SEX", Mode.Inherent);
        table[0x1E] = new("EXG", Mode.Registers);
        table[0x1F] = new("TFR", Mode.Registers);
        table[0x30] = new("LEAX", Mode.Indexed);
        table[0x31] = new("LEAY", Mode.Indexed);
        table[0x32] = new("LEAS", Mode.Indexed);
        table[0x33] = new("LEAU", Mode.Indexed);
        table[0x34] = new("PSHS", Mode.PushS);
        table[0x35] = new("PULS", Mode.PushS);
        table[0x36] = new("PSHU", Mode.PushU);
        table[0x37] = new("PULU", Mode.PushU);
        table[0x39] = new("RTS", Mode.Inherent);
        table[0x3A] = new("ABX", Mode.Inherent);
        table[0x3B] = new("RTI", Mode.Inherent);
        table[0x3C] = new("CWAI", Mode.Immediate8);
        table[0x3D] = new("MUL", Mode.Inherent);
        table[0x3F] = new("SWI", Mode.Inherent);

        // 80-BF działają na A (i X), C0-FF na B (i U, D).
        string[] shared = ["SUB", "CMP", "SBC", "", "AND", "BIT", "LD", "ST", "EOR", "ADC", "OR", "ADD"];
        foreach (var accumulator in new[] { 'A', 'B' })
        {
            var first = accumulator == 'A' ? 0x80 : 0xC0;
            for (var low = 0; low < 12; low++)
            {
                if (low == 3) continue;
                Memory(table, first + low, shared[low] + accumulator, Mode.Immediate8, store: shared[low] == "ST");
            }
        }

        Memory(table, 0x83, "SUBD", Mode.Immediate16);
        Memory(table, 0xC3, "ADDD", Mode.Immediate16);
        Memory(table, 0x8C, "CMPX", Mode.Immediate16);
        Memory(table, 0xCC, "LDD", Mode.Immediate16);
        Memory(table, 0x8D, "JSR", Mode.Immediate16, store: true);
        table[0x8D] = new("BSR", Mode.Relative8);
        Memory(table, 0xCD, "STD", Mode.Immediate16, store: true);
        Memory(table, 0x8E, "LDX", Mode.Immediate16);
        Memory(table, 0xCE, "LDU", Mode.Immediate16);
        Memory(table, 0x8F, "STX", Mode.Immediate16, store: true);
        Memory(table, 0xCF, "STU", Mode.Immediate16, store: true);
        return table;
    }

    private static Op[] BuildPage2()
    {
        var table = new Op[256];
        for (var condition = 1; condition < 16; condition++) table[0x20 + condition] = new("LB" + Branches[condition], Mode.Relative16);
        table[0x3F] = new("SWI2", Mode.Inherent);
        Memory(table, 0x83, "CMPD", Mode.Immediate16);
        Memory(table, 0x8C, "CMPY", Mode.Immediate16);
        Memory(table, 0x8E, "LDY", Mode.Immediate16);
        Memory(table, 0x8F, "STY", Mode.Immediate16, store: true);
        Memory(table, 0xCE, "LDS", Mode.Immediate16);
        Memory(table, 0xCF, "STS", Mode.Immediate16, store: true);
        return table;
    }

    private static Op[] BuildPage3()
    {
        var table = new Op[256];
        table[0x3F] = new("SWI3", Mode.Inherent);
        Memory(table, 0x83, "CMPU", Mode.Immediate16);
        Memory(table, 0x8C, "CMPS", Mode.Immediate16);
        return table;
    }

    // Cztery tryby co 0x10: natychmiastowy (którego zapisy i skoki nie mają), bezpośredni, indeksowany, rozszerzony.
    private static void Memory(Op[] table, int immediateOpcode, string mnemonic, Mode immediate, bool store = false)
    {
        if (!store) table[immediateOpcode] = new(mnemonic, immediate);
        table[immediateOpcode + 0x10] = new(mnemonic, Mode.Direct);
        table[immediateOpcode + 0x20] = new(mnemonic, Mode.Indexed);
        table[immediateOpcode + 0x30] = new(mnemonic, Mode.Extended);
    }
}
