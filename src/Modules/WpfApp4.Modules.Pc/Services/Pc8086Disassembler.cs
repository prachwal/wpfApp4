using System.Globalization;
using System.Text;

namespace WpfApp4.Modules.Pc.Services;

internal static class Pc8086Disassembler
{
    private static readonly string[] Registers8 = ["AL", "CL", "DL", "BL", "AH", "CH", "DH", "BH"];
    private static readonly string[] Registers16 = ["AX", "CX", "DX", "BX", "SP", "BP", "SI", "DI"];
    private static readonly string[] Conditions = ["JO", "JNO", "JB", "JAE", "JE", "JNE", "JBE", "JA", "JS", "JNS", "JP", "JNP", "JL", "JGE", "JLE", "JG"];
    private static readonly string[] Alu = ["ADD", "OR", "ADC", "SBB", "AND", "SUB", "XOR", "CMP"];
    private static readonly string[] Shifts = ["ROL", "ROR", "RCL", "RCR", "SHL", "SHR", "SAL", "SAR"];
    private static readonly string[] EffectiveAddress = ["BX+SI", "BX+DI", "BP+SI", "BP+DI", "SI", "DI", "BP", "BX"];

    public static string Disassemble(uint startAddress, int instructionCount, Func<uint, byte> readByte, bool is80286 = false, uint? logicalIp = null)
    {
        ArgumentNullException.ThrowIfNull(readByte);
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        StringBuilder listing = new();
        uint address = startAddress;
        for (int i = 0; i < Math.Min(instructionCount, 0x1000 / 15); i++)
        {
            DecodedInstruction instruction = Decode(address, readByte, is80286);
            // The original 8086 also executes several undocumented opcode aliases.
            bool unknown = instruction.Text.Contains("DB $", StringComparison.Ordinal);
            if (unknown || logicalIp is not null)
            {
                PcX86InstructionDecoder.Result decoded = PcX86InstructionDecoder.Read(address,
                    unchecked((logicalIp ?? startAddress) + address - startAddress), 16, is80286 ? 286 : 86, false, readByte);
                if (decoded.Supported && (unknown && !instruction.Bytes.Any(static b => b is >= 0xD8 and <= 0xDF)
                    || logicalIp is not null && PcX86InstructionDecoder.IsRelativeBranch(decoded)))
                    instruction = new(decoded.Bytes, PcX86InstructionDecoder.Format(decoded));
            }
            string bytes = string.Join(' ', instruction.Bytes.Select(static value => value.ToString("X2", CultureInfo.InvariantCulture)));
            _ = listing.Append(CultureInfo.InvariantCulture, $"${address:X4}: {bytes,-20} {instruction.Text}").AppendLine();
            if (address > uint.MaxValue - (uint)instruction.Bytes.Count) break;
            address += (uint)instruction.Bytes.Count;
        }

        return listing.ToString();
    }

    private static DecodedInstruction Decode(uint address, Func<uint, byte> readByte, bool is80286)
    {
        List<byte> bytes = [];
        byte Fetch() { byte value = readByte(unchecked(address + (uint)bytes.Count)); bytes.Add(value); return value; }
        byte Peek() => readByte(unchecked(address + (uint)bytes.Count));
        byte opcode;
        List<string> prefixes = [];
        while (IsPrefix(Peek(), is80286) && bytes.Count < 8)
        {
            byte prefix = Fetch();
            prefixes.Add(prefix switch { 0xF0 or 0xF1 => "LOCK", 0xF2 => "REPNE", 0xF3 => "REP", 0x26 => "ES:", 0x2E => "CS:", 0x36 => "SS:", _ => "DS:" });
        }

        opcode = Fetch();
        if (opcode == 0x0F && is80286)
        {
            return Decode80286Escape(bytes, Fetch, Fetch16);
        }
        if (is80286 && opcode is 0x60 or 0x61 or 0xC8 or 0xC9)
        {
            string instruction = opcode switch
            {
                0x60 => "PUSHA",
                0x61 => "POPA",
                0xC8 => $"ENTER #${Fetch16():X4},#${Fetch():X2}",
                _ => "LEAVE"
            };
            return new DecodedInstruction(bytes, prefixes.Count == 0 ? instruction : $"{string.Join(' ', prefixes)} {instruction}");
        }
        string mnemonic;
        string operands = string.Empty;
        bool modRm = false;
        int immediate = 0;
        bool relative8 = false;
        bool relative16 = false;

        if (opcode <= 0x3D && (opcode & 7) <= 5)
        {
            int kind = opcode >> 3;
            mnemonic = Alu[kind & 7];
            int form = opcode & 7;
            modRm = form <= 3;
            immediate = form == 4 ? 1 : form == 5 ? 2 : 0;
            if (form == 4) mnemonic += " AL";
            if (form == 5) mnemonic += " AX";
        }
        else if (opcode is >= 0x40 and <= 0x47) { mnemonic = $"INC {Registers16[opcode & 7]}"; }
        else if (opcode is >= 0x48 and <= 0x4F) { mnemonic = $"DEC {Registers16[opcode & 7]}"; }
        else if (opcode is >= 0x50 and <= 0x57) { mnemonic = $"PUSH {Registers16[opcode & 7]}"; }
        else if (opcode is >= 0x58 and <= 0x5F) { mnemonic = $"POP {Registers16[opcode & 7]}"; }
        else if (is80286 && opcode is 0x62 or 0x63) { mnemonic = opcode == 0x62 ? "BOUND" : "ARPL"; modRm = true; }
        else if (is80286 && opcode is 0x68 or 0x6A) { mnemonic = "PUSH"; immediate = opcode == 0x68 ? 2 : 1; }
        else if (is80286 && opcode is 0x69 or 0x6B) { mnemonic = "IMUL"; modRm = true; immediate = opcode == 0x69 ? 2 : 1; }
        else if (is80286 && opcode is >= 0x6C and <= 0x6F) { mnemonic = opcode switch { 0x6C => "INSB", 0x6D => "INSW", 0x6E => "OUTSB", _ => "OUTSW" }; }
        else if (opcode is >= 0x70 and <= 0x7F || !is80286 && opcode is >= 0x60 and <= 0x6F) { mnemonic = Conditions[opcode & 15]; relative8 = true; }
        else if (opcode is >= 0x80 and <= 0x83) { mnemonic = "GRP1"; modRm = true; immediate = opcode is 0x81 ? 2 : 1; }
        else if (opcode is >= 0x84 and <= 0x8F) { mnemonic = opcode switch { 0x84 or 0x85 => "TEST", 0x86 or 0x87 => "XCHG", 0x88 or 0x89 or 0x8A or 0x8B => "MOV", 0x8C or 0x8E => "MOV", 0x8D => "LEA", _ => "POP" }; modRm = true; }
        else if (opcode is >= 0x90 and <= 0x97) { mnemonic = opcode == 0x90 ? "NOP" : $"XCHG AX,{Registers16[opcode & 7]}"; }
        else if (opcode is >= 0xA0 and <= 0xA3) { mnemonic = "MOV"; }
        else if (opcode is 0xA8 or 0xA9) { mnemonic = (opcode & 1) == 0 ? "TEST AL" : "TEST AX"; immediate = (opcode & 1) == 0 ? 1 : 2; }
        else if (opcode is >= 0xB0 and <= 0xB7) { mnemonic = $"MOV {Registers8[opcode & 7]}"; immediate = 1; }
        else if (opcode is >= 0xB8 and <= 0xBF) { mnemonic = $"MOV {Registers16[opcode & 7]}"; immediate = 2; }
        else if (is80286 && opcode is 0xC0 or 0xC1) { mnemonic = "SHIFT"; modRm = true; immediate = 1; }
        else if (opcode is 0xC2 or 0xCA || !is80286 && opcode is 0xC0 or 0xC8) { mnemonic = opcode is 0xC0 or 0xC2 ? "RET" : "RETF"; immediate = 2; }
        else if (opcode is 0xC3 or 0xCB || !is80286 && opcode is 0xC1 or 0xC9) { mnemonic = opcode is 0xC1 or 0xC3 ? "RET" : "RETF"; }
        else if (opcode is 0xC4 or 0xC5 or 0xC6 or 0xC7) { mnemonic = opcode is 0xC4 ? "LES" : opcode is 0xC5 ? "LDS" : "MOV"; modRm = true; immediate = opcode is 0xC6 ? 1 : opcode is 0xC7 ? 2 : 0; }
        else if (opcode == 0xCC) { mnemonic = "INT3"; }
        else if (opcode == 0xCD) { mnemonic = "INT"; immediate = 1; }
        else if (opcode is 0xCE or 0xCF) { mnemonic = opcode == 0xCE ? "INTO" : "IRET"; }
        else if (opcode is >= 0xD0 and <= 0xD3) { mnemonic = "SHIFT"; modRm = true; }
        else if (opcode is 0xD4 or 0xD5) { mnemonic = opcode == 0xD4 ? "AAM" : "AAD"; immediate = 1; }
        else if (opcode == 0xD7) { mnemonic = "XLAT"; }
        else if (opcode is >= 0xD8 and <= 0xDF) { mnemonic = "ESC"; modRm = true; }
        else if (opcode is >= 0xE0 and <= 0xE3) { mnemonic = opcode switch { 0xE0 => "LOOPNE", 0xE1 => "LOOPE", 0xE2 => "LOOP", _ => "JCXZ" }; relative8 = true; }
        else if (opcode is 0xE4 or 0xE5 or 0xE6 or 0xE7) { mnemonic = opcode is 0xE4 or 0xE5 ? "IN" : "OUT"; immediate = 1; }
        else if (opcode is 0xE8 or 0xE9) { mnemonic = opcode == 0xE8 ? "CALL" : "JMP"; relative16 = true; }
        else if (opcode == 0xEA || opcode == 0x9A) { mnemonic = opcode == 0xEA ? "JMP FAR" : "CALL FAR"; immediate = 4; }
        else if (opcode == 0xEB) { mnemonic = "JMP"; relative8 = true; }
        else if (opcode is >= 0xEC and <= 0xEF) { mnemonic = opcode is 0xEC or 0xED ? "IN" : "OUT"; }
        else if (opcode == 0xF4) { mnemonic = "HLT"; }
        else if (opcode is 0xF5 or >= 0xF8 and <= 0xFD) { mnemonic = opcode switch { 0xF5 => "CMC", 0xF8 => "CLC", 0xF9 => "STC", 0xFA => "CLI", 0xFB => "STI", 0xFC => "CLD", _ => "STD" }; }
        else if (opcode is 0xF6 or 0xF7) { mnemonic = "GRP3"; modRm = true; }
        else if (opcode is 0xFE or 0xFF) { mnemonic = "GRP45"; modRm = true; }
        else { mnemonic = FixedMnemonic(opcode); }

        byte modRmByte = 0;
        int mod = 0, reg = 0, rm = 0, displacement = 0;
        bool directAddress = false;
        string rmOperand = string.Empty;
        string regOperand = string.Empty;
        string modRmOperands = string.Empty;
        if (modRm)
        {
            modRmByte = Fetch();
            mod = modRmByte >> 6;
            reg = (modRmByte >> 3) & 7;
            rm = modRmByte & 7;
            if (mod == 0 && rm == 6) { displacement = Fetch16(); directAddress = true; }
            else if (mod == 1) displacement = unchecked((sbyte)Fetch());
            else if (mod == 2) displacement = unchecked((short)Fetch16());
            if (is80286 && opcode is 0x8C or 0x8E && (reg > 3 || opcode == 0x8E && reg == 1))
                return new DecodedInstruction(bytes, $"DB ${opcode:X2},${modRmByte:X2}");
            if (opcode is 0xF6 or 0xF7 && ((modRmByte >> 3) & 7) <= 1) immediate = (opcode & 1) == 0 ? 1 : 2;
            if (opcode is 0x80 or 0x81 or 0x82 or 0x83) mnemonic = Alu[(modRmByte >> 3) & 7];
            if (opcode is 0xC0 or 0xC1 or 0xD0 or 0xD1 or 0xD2 or 0xD3) mnemonic = Shifts[(modRmByte >> 3) & 7];

            bool byteWidth = opcode is 0x80 or 0x82 or 0x84 or 0x86 or 0x88 or 0x8A or 0xC0 or 0xC6 or 0xD0 or 0xD2 or 0xF6 or 0xFE ||
                (opcode <= 0x3D && (opcode & 1) == 0);
            rmOperand = FormatRm(mod, rm, displacement, directAddress, byteWidth);
            if (opcode is >= 0xD8 and <= 0xDF)
            {
                string decoded = PcX87Disassembler.Decode(opcode, modRmByte, rmOperand, is80286, is387: false);
                return new DecodedInstruction(bytes, prefixes.Count == 0 ? decoded : $"{string.Join(' ', prefixes)} {decoded}");
            }
            regOperand = byteWidth ? Registers8[reg] : Registers16[reg];
            modRmOperands = opcode switch
            {
                <= 0x3D when (opcode & 7) <= 3 => (opcode & 2) == 0 ? $"{rmOperand},{regOperand}" : $"{regOperand},{rmOperand}",
                0x80 or 0x81 or 0x82 or 0x83 => rmOperand,
                0x62 or 0x69 or 0x6B => $"{regOperand},{rmOperand}",
                0x63 or 0x84 or 0x85 or 0x86 or 0x87 => $"{rmOperand},{regOperand}",
                0x88 or 0x89 => $"{rmOperand},{regOperand}",
                0x8A or 0x8B => $"{regOperand},{rmOperand}",
                0x8C => $"{rmOperand},{SegmentRegisters[reg]}",
                0x8D or 0xC4 or 0xC5 => $"{Registers16[reg]},{rmOperand}",
                0x8E => $"{SegmentRegisters[reg]},{rmOperand}",
                0x8F => rmOperand,
                0xC6 or 0xC7 => rmOperand,
                0xC0 or 0xC1 => rmOperand,
                0xD0 or 0xD1 => $"{rmOperand},1",
                0xD2 or 0xD3 => $"{rmOperand},CL",
                0xD8 or 0xD9 or 0xDA or 0xDB or 0xDC or 0xDD or 0xDE or 0xDF => $"{reg},{rmOperand}",
                0xF6 or 0xF7 or 0xFE or 0xFF => rmOperand,
                _ => rmOperand
            };
            if (opcode is 0xFE or 0xFF) mnemonic = opcode == 0xFE ? reg switch { 0 => "INC", 1 => "DEC", _ => "DB" } : reg switch { 0 => "INC", 1 => "DEC", 2 => "CALL", 3 => "CALL FAR", 4 => "JMP", 5 => "JMP FAR", 6 => "PUSH", _ => "DB" };
            else if (opcode is 0xF6 or 0xF7) mnemonic = reg switch { 0 => "TEST", 1 => "TEST", 2 => "NOT", 3 => "NEG", 4 => "MUL", 5 => "IMUL", 6 => "DIV", _ => "IDIV" };
        }

        string immediateOperand = string.Empty;
        if (relative8)
        {
            sbyte branchDisplacement = unchecked((sbyte)Fetch());
            operands = $"${RelativeTarget(address, bytes.Count, branchDisplacement):X4}";
        }
        else if (relative16)
        {
            short branchDisplacement = unchecked((short)Fetch16());
            operands = $"${RelativeTarget(address, bytes.Count, branchDisplacement):X4}";
        }
        else if (immediate == 1)
        {
            byte value = Fetch();
            sbyte signedValue = unchecked((sbyte)value);
            immediateOperand = (opcode == 0x83 || is80286 && opcode is 0x6A or 0x6B) && signedValue < 0
                ? $"#-${-signedValue:X2}"
                : $"#${value:X2}";
        }
        else if (immediate == 2) immediateOperand = $"#${Fetch16():X4}";
        else if (immediate == 4) { ushort offset = Fetch16(); operands = $"${Fetch16():X4}:{offset:X4}"; }

        if (modRmOperands.Length > 0)
        {
            operands = modRmOperands;
            if (immediateOperand.Length > 0) operands += $",{immediateOperand}";
        }
        else if (immediateOperand.Length > 0)
        {
            operands = immediateOperand;
        }

        if (opcode is >= 0xA0 and <= 0xA3)
        {
            ushort directOperandAddress = Fetch16();
            string accumulator = (opcode & 1) == 0 ? "AL" : "AX";
            operands = opcode is 0xA0 or 0xA1 ? $"{accumulator},[${directOperandAddress:X4}]" : $"[${directOperandAddress:X4}],{accumulator}";
        }

        if ((opcode is >= 0xB0 and <= 0xBF || opcode is >= 0x04 and <= 0x3D && (opcode & 7) is 4 or 5 || opcode is 0xA8 or 0xA9) && operands.StartsWith("#$", StringComparison.Ordinal))
            mnemonic += $",{operands}";
        else if (operands.Length > 0) mnemonic += $" {operands}";
        else if (modRm && modRmOperands.Length == 0) mnemonic += $" [modrm=${modRmByte:X2}]";
        else if (opcode is >= 0x00 and <= 0x3D && (opcode & 7) <= 3) mnemonic += " [modrm]";
        if (prefixes.Count > 0) mnemonic = string.Join(' ', prefixes) + " " + mnemonic;
        return new DecodedInstruction(bytes, mnemonic);

        ushort Fetch16() { int low = Fetch(); return (ushort)(low | Fetch() << 8); }
    }

    private static DecodedInstruction Decode80286Escape(List<byte> bytes, Func<byte> fetch, Func<ushort> fetch16)
    {
        byte opcode = fetch();
        if (opcode == 0x05) return new(bytes, "LOADALL");
        if (opcode == 0x06) return new(bytes, "CLTS");
        if (opcode is < 0x00 or > 0x03) return new(bytes, $"DB $0F,${opcode:X2}");

        byte modRm = fetch();
        int mod = modRm >> 6;
        int reg = (modRm >> 3) & 7;
        int rm = modRm & 7;
        int displacement = 0;
        bool directAddress = false;
        if (mod == 0 && rm == 6) { displacement = fetch16(); directAddress = true; }
        else if (mod == 1) displacement = unchecked((sbyte)fetch());
        else if (mod == 2) displacement = unchecked((short)fetch16());
        string rmOperand = FormatRm(mod, rm, displacement, directAddress, byteWidth: false);

        if (opcode == 0x00 && reg > 5 || opcode == 0x01 && (reg is 5 or 7 || reg <= 3 && mod == 3))
            return new(bytes, $"DB $0F,${opcode:X2},${modRm:X2}");

        string mnemonic;
        string operands;
        switch (opcode)
        {
            case 0x00:
                mnemonic = reg switch { 0 => "SLDT", 1 => "STR", 2 => "LLDT", 3 => "LTR", 4 => "VERR", 5 => "VERW", _ => $"DB $0F,$00" };
                operands = rmOperand;
                break;
            case 0x01:
                mnemonic = reg switch { 0 => "SGDT", 1 => "SIDT", 2 => "LGDT", 3 => "LIDT", 4 => "SMSW", 6 => "LMSW", _ => $"DB $0F,$01" };
                operands = rmOperand;
                break;
            default:
                mnemonic = opcode == 0x02 ? "LAR" : "LSL";
                operands = $"{Registers16[(modRm >> 3) & 7]},{rmOperand}";
                break;
        }

        return new(bytes, $"{mnemonic} {operands}");
    }

    private static bool IsPrefix(byte opcode, bool is80286) => opcode is 0xF0 or 0xF2 or 0xF3 or 0x26 or 0x2E or 0x36 or 0x3E || !is80286 && opcode == 0xF1;

    // The physical address alone does not identify CS, so an IP wrap at the end of
    // its segment cannot be determined. Apply the signed displacement linearly.
    private static uint RelativeTarget(uint address, int length, int displacement) =>
        unchecked(address + (uint)length + (uint)displacement);

    private static readonly string[] SegmentRegisters = ["ES", "CS", "SS", "DS", "??", "??", "??", "??"];

    private static string FormatRm(int mod, int rm, int displacement, bool directAddress, bool byteWidth)
    {
        if (mod == 3) return byteWidth ? Registers8[rm] : Registers16[rm];
        if (directAddress) return $"[${displacement:X4}]";
        string expression = mod == 0 ? EffectiveAddress[rm] : rm == 6 ? "BP" : EffectiveAddress[rm];
        if (displacement > 0) expression += $"+${displacement:X}";
        else if (displacement < 0) expression += $"-${-displacement:X}";
        return $"[{expression}]";
    }

    private static string FixedMnemonic(byte opcode) => opcode switch
    {
        0x06 => "PUSH ES", 0x07 => "POP ES", 0x0E => "PUSH CS", 0x0F => "POP CS", 0x16 => "PUSH SS", 0x17 => "POP SS", 0x1E => "PUSH DS", 0x1F => "POP DS",
        0x27 => "DAA", 0x2F => "DAS", 0x37 => "AAA", 0x3F => "AAS", 0x98 => "CBW", 0x99 => "CWD", 0x9B => "WAIT", 0x9C => "PUSHF", 0x9D => "POPF", 0x9E => "SAHF", 0x9F => "LAHF",
        0xA4 => "MOVSB", 0xA5 => "MOVSW", 0xA6 => "CMPSB", 0xA7 => "CMPSW", 0xAA => "STOSB", 0xAB => "STOSW", 0xAC => "LODSB", 0xAD => "LODSW", 0xAE => "SCASB", 0xAF => "SCASW",
        0xD6 => "SALC", 0xF1 => "DB $F1", 0xF5 => "CMC", _ => $"DB ${opcode:X2}"
    };

    private sealed record DecodedInstruction(List<byte> Bytes, string Text);
}
