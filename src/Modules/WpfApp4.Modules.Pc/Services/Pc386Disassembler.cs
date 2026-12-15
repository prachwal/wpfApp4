using System.Globalization;
using System.Text;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>Common 80386/80486 real-mode integer instructions used by the PC debugger.</summary>
internal static class Pc386Disassembler
{
    private static readonly string[] Registers8 = ["AL", "CL", "DL", "BL", "AH", "CH", "DH", "BH"];
    private static readonly string[] Registers16 = ["AX", "CX", "DX", "BX", "SP", "BP", "SI", "DI"];
    private static readonly string[] Registers32 = ["EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI"];
    private static readonly string[] SegmentRegisters = ["ES", "CS", "SS", "DS", "FS", "GS"];
    private static readonly string[] Conditions = ["JO", "JNO", "JB", "JAE", "JE", "JNE", "JBE", "JA", "JS", "JNS", "JP", "JNP", "JL", "JGE", "JLE", "JG"];
    private static readonly string[] Alu = ["ADD", "OR", "ADC", "SBB", "AND", "SUB", "XOR", "CMP"];
    private static readonly string[] Shifts = ["ROL", "ROR", "RCL", "RCR", "SHL", "SHR", "SHL", "SAR"];
    private static readonly string[] EffectiveAddress16 = ["BX+SI", "BX+DI", "BP+SI", "BP+DI", "SI", "DI", "BP", "BX"];
    private static readonly string[] EffectiveAddress32 = ["EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI"];

    public static string Disassemble(uint startAddress, int instructionCount, Func<uint, byte> readByte, bool is486 = false, bool supportsCpuid = false, bool default32 = false, uint? logicalIp = null)
    {
        ArgumentNullException.ThrowIfNull(readByte);
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        StringBuilder listing = new();
        uint address = startAddress;
        for (int i = 0; i < Math.Min(instructionCount, 0x1000 / 15); i++)
        {
            DecodedInstruction instruction = Decode(address, readByte, is486, supportsCpuid, default32);
            bool unknown = instruction.Text.Contains("DB $", StringComparison.Ordinal);
            if (unknown || logicalIp is not null)
            {
                PcX86InstructionDecoder.Result decoded = PcX86InstructionDecoder.Read(address,
                    unchecked((logicalIp ?? startAddress) + address - startAddress), default32 ? 32 : 16, is486 ? 486 : 386, supportsCpuid, readByte);
                if (decoded.Supported && (unknown && !IsX87(instruction.Bytes) || logicalIp is not null && PcX86InstructionDecoder.IsRelativeBranch(decoded)))
                    instruction = new(decoded.Bytes, PcX86InstructionDecoder.Format(decoded));
            }
            string bytes = string.Join(' ', instruction.Bytes.Select(static value => value.ToString("X2", CultureInfo.InvariantCulture)));
            _ = listing.Append(CultureInfo.InvariantCulture, $"${address:X8}: {bytes,-30} {instruction.Text}").AppendLine();
            if (address > uint.MaxValue - (uint)instruction.Bytes.Count) break;
            address += (uint)instruction.Bytes.Count;
        }
        return listing.ToString();
    }

    private static bool IsX87(List<byte> bytes) => bytes.Any(static b => b is >= 0xD8 and <= 0xDF);

    private static DecodedInstruction Decode(uint address, Func<uint, byte> readByte, bool is486, bool supportsCpuid, bool default32)
    {
        List<byte> bytes = [];
        byte Fetch() { byte value = readByte(address + (uint)bytes.Count); bytes.Add(value); return value; }
        uint Fetch32() { uint low = Fetch16(); return low | (uint)Fetch16() << 16; }
        ushort Fetch16() { int low = Fetch(); return (ushort)(low | Fetch() << 8); }
        uint FetchOperand(bool operand32) => operand32 ? Fetch32() : Fetch16();
        bool operand32 = default32, address32 = default32;
        List<string> prefixes = [];
        byte opcode = Peek();
        while (opcode is 0x66 or 0x67 or 0xF0 or 0xF2 or 0xF3 or 0x26 or 0x2E or 0x36 or 0x3E or 0x64 or 0x65)
        {
            opcode = Fetch();
            switch (opcode)
            {
                case 0x66: operand32 = !default32; prefixes.Add(default32 ? "o16" : "o32"); break;
                case 0x67: address32 = !default32; prefixes.Add(default32 ? "a16" : "a32"); break;
                case 0xF0: prefixes.Add("LOCK"); break;
                case 0xF2: prefixes.Add("REPNE"); break;
                case 0xF3: prefixes.Add("REP"); break;
                case 0x26: prefixes.Add("ES:"); break;
                case 0x2E: prefixes.Add("CS:"); break;
                case 0x36: prefixes.Add("SS:"); break;
                case 0x3E: prefixes.Add("DS:"); break;
                case 0x64: prefixes.Add("FS:"); break;
                case 0x65: prefixes.Add("GS:"); break;
            }
            opcode = Peek();
            if (bytes.Count == 14) break;
        }
        opcode = Fetch();
        string mnemonic;
        string operands = string.Empty;
        string? fixedInstruction = opcode switch
        {
            0x06 => "PUSH ES", 0x07 => "POP ES", 0x0E => "PUSH CS", 0x16 => "PUSH SS", 0x17 => "POP SS", 0x1E => "PUSH DS", 0x1F => "POP DS",
            0x27 => "DAA", 0x2F => "DAS", 0x37 => "AAA", 0x3F => "AAS",
            0x98 => operand32 ? "CWDE" : "CBW", 0x99 => operand32 ? "CDQ" : "CWD", 0x9B => "WAIT",
            0x9C => operand32 ? "PUSHFD" : "PUSHF", 0x9D => operand32 ? "POPFD" : "POPF", 0x9E => "SAHF", 0x9F => "LAHF",
            0xCB => "RETF", 0xCC => "INT3", 0xCE => "INTO", 0xCF => operand32 ? "IRETD" : "IRET",
            0xD6 => "SALC", 0xD7 => "XLAT", 0xF5 => "CMC", 0xF8 => "CLC", 0xF9 => "STC", 0xFA => "CLI",
            0xFB => "STI", 0xFC => "CLD", 0xFD => "STD", _ => null
        };
        if (fixedInstruction is not null) return Finish(fixedInstruction);
        if (opcode is >= 0x91 and <= 0x97) return Finish($"XCHG {Reg(0, operand32)},{Reg(opcode & 7, operand32)}");
        if (opcode is 0x04 or 0x0C or 0x14 or 0x1C or 0x24 or 0x2C or 0x34 or 0x3C)
            return Finish($"{Alu[opcode >> 3]} AL,#${Fetch():X2}");
        if (opcode is 0x68 or 0x6A)
        {
            uint value = opcode == 0x68 ? FetchOperand(operand32) : SignExtendByte(Fetch(), operand32);
            return Finish($"PUSH #${value.ToString(operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}");
        }
        if (opcode is 0x62 or 0x63 or 0x69 or 0x6B or 0x84 or 0x85 or 0x86 or 0x87 or 0x8F or 0xC4 or 0xC5)
        {
            byte modRm = Fetch();
            int group = (modRm >> 3) & 7;
            bool byteWidth = opcode is 0x84 or 0x86;
            bool wordOnly = opcode == 0x63;
            string rm = FormatRm(modRm, address32, operand32 && !wordOnly, byteWidth, Fetch, Fetch16, Fetch32);
            string reg = byteWidth ? Registers8[group] : Reg(group, operand32 && !wordOnly);
            if (opcode is 0x62 or 0xC4 or 0xC5 && modRm >= 0xC0 || opcode == 0x8F && group != 0)
                return Finish($"DB ${opcode:X2},${modRm:X2}");
            if (opcode is 0x69 or 0x6B)
            {
                uint value = opcode == 0x69 ? FetchOperand(operand32) : SignExtendByte(Fetch(), operand32);
                return Finish($"IMUL {reg},{rm},#${value.ToString(operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}");
            }
            return Finish(opcode switch
            {
                0x62 => $"BOUND {reg},{rm}", 0x63 => $"ARPL {rm},{reg}", 0x84 or 0x85 => $"TEST {rm},{reg}",
                0x86 or 0x87 => $"XCHG {rm},{reg}", 0x8F => $"POP {rm}", 0xC4 => $"LES {reg},{rm}", _ => $"LDS {reg},{rm}"
            });
        }
        if (opcode is >= 0x6C and <= 0x6F)
        {
            string stem = opcode < 0x6E ? "INS" : "OUTS";
            return Finish(stem + ((opcode & 1) == 0 ? "B" : operand32 ? "D" : "W"));
        }
        if (opcode is 0xC0 or 0xC1 or 0xD0 or 0xD1 or 0xD2 or 0xD3)
        {
            byte modRm = Fetch();
            string rm = FormatRm(modRm, address32, operand32, (opcode & 1) == 0, Fetch, Fetch16, Fetch32);
            string count = opcode is 0xC0 or 0xC1 ? $"#${Fetch():X2}" : opcode is 0xD0 or 0xD1 ? "1" : "CL";
            return Finish($"{Shifts[(modRm >> 3) & 7]} {rm},{count}");
        }
        if (opcode is 0xFE or 0xFF)
        {
            byte modRm = Fetch();
            int group = (modRm >> 3) & 7;
            string rm = FormatRm(modRm, address32, operand32, opcode == 0xFE, Fetch, Fetch16, Fetch32);
            string? operation = opcode == 0xFE ? group switch { 0 => "INC", 1 => "DEC", _ => null }
                : group switch { 0 => "INC", 1 => "DEC", 2 => "CALL", 3 when modRm < 0xC0 => "CALL FAR", 4 => "JMP", 5 when modRm < 0xC0 => "JMP FAR", 6 => "PUSH", _ => null };
            return Finish(operation is null ? $"DB ${opcode:X2},${modRm:X2}" : $"{operation} {rm}");
        }
        if (opcode is >= 0xB0 and <= 0xB7)
            return Finish($"MOV {Registers8[opcode & 7]},#${Fetch():X2}");
        if (opcode is >= 0xB8 and <= 0xBF)
            return Finish($"MOV {Reg(opcode & 7, operand32)},#${FetchOperand(operand32).ToString(operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}");
        if (opcode is >= 0x40 and <= 0x4F)
            return Finish($"{(opcode < 0x48 ? "INC" : "DEC")} {Reg(opcode & 7, operand32)}");
        if (opcode is >= 0x50 and <= 0x5F)
            return Finish($"{(opcode < 0x58 ? "PUSH" : "POP")} {Reg(opcode & 7, operand32)}");
        if (opcode is 0x60 or 0x61) return Finish(opcode == 0x60 ? operand32 ? "PUSHAD" : "PUSHA" : operand32 ? "POPAD" : "POPA");
        if (opcode is >= 0x70 and <= 0x7F)
        {
            sbyte displacement = unchecked((sbyte)Fetch());
            return Finish($"{Conditions[opcode & 15]} ${unchecked(address + (uint)bytes.Count + (uint)displacement):X8}");
        }
        if (opcode == 0x90) return Finish("NOP");
        if (opcode == 0xF4) return Finish("HLT");
        if (opcode == 0xC3) return Finish("RET");
        if (opcode == 0xC2) return Finish($"RET ${Fetch16():X4}");
        if (opcode == 0xCA) return Finish($"RETF ${Fetch16():X4}");
        if (opcode == 0xCD) return Finish($"INT ${Fetch():X2}");
        if (opcode == 0xC8) return Finish($"ENTER ${Fetch16():X4},${Fetch():X2}");
        if (opcode == 0xC9) return Finish("LEAVE");
        if (opcode is 0x9A or 0xEA)
        {
            uint offset = FetchOperand(operand32);
            ushort segment = Fetch16();
            return Finish($"{(opcode == 0x9A ? "CALL" : "JMP")} FAR ${segment:X4}:{offset.ToString(operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}");
        }
        if (opcode is >= 0xE0 and <= 0xE3)
        {
            sbyte displacement = unchecked((sbyte)Fetch());
            string operation = opcode switch { 0xE0 => "LOOPNE", 0xE1 => "LOOPE", 0xE2 => "LOOP", _ => address32 ? "JECXZ" : "JCXZ" };
            return Finish($"{operation} ${unchecked(address + (uint)bytes.Count + (uint)displacement):X8}");
        }
        if (opcode is >= 0xE4 and <= 0xE7 or >= 0xEC and <= 0xEF)
        {
            string accumulator = (opcode & 1) == 0 ? "AL" : Reg(0, operand32);
            string port = opcode < 0xEC ? $"${Fetch():X2}" : "DX";
            return Finish((opcode & 2) == 0 ? $"IN {accumulator},{port}" : $"OUT {port},{accumulator}");
        }
        if (opcode is 0xD4 or 0xD5) return Finish($"{(opcode == 0xD4 ? "AAM" : "AAD")} ${Fetch():X2}");
        if (opcode == 0xEB)
        {
            sbyte displacement = unchecked((sbyte)Fetch());
            return Finish($"JMP ${unchecked(address + (uint)bytes.Count + (uint)displacement):X8}");
        }
        if (opcode is 0xE8 or 0xE9)
        {
            int displacement = operand32 ? unchecked((int)Fetch32()) : unchecked((short)Fetch16());
            uint target = unchecked(address + (uint)bytes.Count + (uint)displacement);
            return Finish($"{(opcode == 0xE8 ? "CALL" : "JMP")} ${target:X8}");
        }
        if (opcode is 0x05 or 0x0D or 0x15 or 0x1D or 0x25 or 0x2D or 0x35 or 0x3D)
        {
            int kind = opcode >> 3;
            return Finish($"{Alu[kind]} {Reg(0, operand32)},#${FetchOperand(operand32).ToString(operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}");
        }
        if (opcode is >= 0xA0 and <= 0xA3)
        {
            uint offset = address32 ? Fetch32() : Fetch16();
            string accumulator = (opcode & 1) == 0 ? "AL" : Reg(0, operand32);
            return Finish(opcode is 0xA0 or 0xA1 ? $"MOV {accumulator},[${offset:X}]" : $"MOV [${offset:X}],{accumulator}");
        }
        if (opcode is 0xA8 or 0xA9)
        {
            bool byteWidth = opcode == 0xA8;
            uint value = byteWidth ? Fetch() : FetchOperand(operand32);
            return Finish($"TEST {(byteWidth ? "AL" : Reg(0, operand32))},#${value.ToString(byteWidth ? "X2" : operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}");
        }
        if (opcode is >= 0xA4 and <= 0xAF)
        {
            string stem = opcode switch { 0xA4 or 0xA5 => "MOVS", 0xA6 or 0xA7 => "CMPS", 0xAA or 0xAB => "STOS", 0xAC or 0xAD => "LODS", 0xAE or 0xAF => "SCAS", _ => string.Empty };
            string suffix = (opcode & 1) == 0 ? "B" : operand32 ? "D" : "W";
            return Finish(stem + suffix);
        }
        if (opcode is >= 0xD8 and <= 0xDF)
        {
            byte modRm = Fetch();
            string memory = FormatRm(modRm, address32, operand32: false, byteWidth: false, Fetch, Fetch16, Fetch32);
            return Finish(PcX87Disassembler.Decode(opcode, modRm, memory, is286: false, is387: true));
        }
        if (opcode == 0x0F) return DecodeEscape(address, bytes, Fetch, Fetch16, Fetch32, operand32, address32, prefixes, is486, supportsCpuid);
        if (opcode is 0x8C or 0x8E)
        {
            byte modRm = Fetch();
            int segment = (modRm >> 3) & 7;
            string rm = FormatRm(modRm, address32, opcode == 0x8C && modRm >= 0xC0 && operand32, false, Fetch, Fetch16, Fetch32);
            if (segment > 5 || opcode == 0x8E && segment == 1) return Finish($"DB ${opcode:X2},${modRm:X2}");
            string name = SegmentRegisters[segment];
            return Finish(opcode == 0x8C ? $"MOV {rm},{name}" : $"MOV {name},{rm}");
        }
        if (opcode is 0x88 or 0x89 or 0x8A or 0x8B or 0x8D or
            0x00 or 0x01 or 0x02 or 0x03 or 0x08 or 0x09 or 0x0A or 0x0B or 0x10 or 0x11 or 0x12 or 0x13 or 0x18 or 0x19 or 0x1A or 0x1B or
            0x20 or 0x21 or 0x22 or 0x23 or 0x28 or 0x29 or 0x2A or 0x2B or 0x30 or 0x31 or 0x32 or 0x33 or 0x38 or 0x39 or 0x3A or 0x3B or
            0x80 or 0x81 or 0x82 or 0x83 or 0xC6 or 0xC7 or 0xF6 or 0xF7)
        {
            byte modRm = Fetch();
            int group = (modRm >> 3) & 7;
            bool byteWidth = opcode is 0x80 or 0x82 or 0xC6 or 0xF6 or 0x88 or 0x8A or
                0x00 or 0x02 or 0x08 or 0x0A or 0x10 or 0x12 or 0x18 or 0x1A or 0x20 or 0x22 or 0x28 or 0x2A or 0x30 or 0x32 or 0x38 or 0x3A;
            string rm = FormatRm(modRm, address32, operand32, byteWidth, Fetch, Fetch16, Fetch32);
            string reg = byteWidth ? Registers8[group] : Reg(group, operand32);
            switch (opcode)
            {
                case 0x88: case 0x89: operands = $"{rm},{reg}"; mnemonic = "MOV"; break;
                case 0x8A: case 0x8B: operands = $"{reg},{rm}"; mnemonic = "MOV"; break;
                case 0x8D:
                    if (modRm >= 0xC0) return Finish($"DB ${opcode:X2},${modRm:X2}");
                    operands = $"{reg},{rm}"; mnemonic = "LEA"; break;
                case 0x80: case 0x81: case 0x82: case 0x83:
                    mnemonic = Alu[group];
                    uint aluImmediate;
                    if (opcode is 0x80 or 0x82) aluImmediate = Fetch();
                    else if (opcode == 0x83)
                    {
                        sbyte signedImmediate = unchecked((sbyte)Fetch());
                        aluImmediate = operand32 ? unchecked((uint)(int)signedImmediate) : unchecked((ushort)signedImmediate);
                    }
                    else aluImmediate = FetchOperand(operand32);
                    operands = $"{rm},#${aluImmediate.ToString(opcode is 0x80 or 0x82 ? "X2" : operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}";
                    break;
                case 0xC6: case 0xC7:
                    if (group != 0) return Finish($"DB ${opcode:X2},${modRm:X2}");
                    mnemonic = "MOV";
                    uint moveImmediate = byteWidth ? Fetch() : FetchOperand(operand32);
                    operands = $"{rm},#${moveImmediate.ToString(byteWidth ? "X2" : operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}";
                    break;
                case 0xF6: case 0xF7:
                    mnemonic = group switch { 0 or 1 => "TEST", 2 => "NOT", 3 => "NEG", 4 => "MUL", 5 => "IMUL", 6 => "DIV", _ => "IDIV" };
                    if (group <= 1) operands = $"{rm},#${(byteWidth ? Fetch() : FetchOperand(operand32)).ToString(byteWidth ? "X2" : operand32 ? "X8" : "X4", CultureInfo.InvariantCulture)}";
                    else operands = rm;
                    break;
                default:
                    mnemonic = Alu[opcode >> 3];
                    operands = (opcode & 2) == 0 ? $"{rm},{reg}" : $"{reg},{rm}";
                    break;
            }
            return Finish($"{mnemonic} {operands}");
        }
        return Finish($"DB ${opcode:X2}");

        byte Peek() => readByte(address + (uint)bytes.Count);
        static uint SignExtendByte(byte value, bool wide) => wide ? unchecked((uint)(sbyte)value) : unchecked((ushort)(sbyte)value);
        DecodedInstruction Finish(string text) => new(bytes, prefixes.Count == 0 ? text : $"{string.Join(' ', prefixes)} {text}");
    }

    private static DecodedInstruction DecodeEscape(uint address, List<byte> bytes, Func<byte> fetch, Func<ushort> fetch16, Func<uint> fetch32,
        bool operand32, bool address32, List<string> prefixes, bool is486, bool supportsCpuid)
    {
        byte opcode = fetch();
        if (opcode is 0x00 or 0x01)
        {
            byte modRm = fetch();
            int reg = (modRm >> 3) & 7;
            string rm = FormatRm(modRm, address32, operand32: opcode == 0x01 && reg == 4 && operand32, byteWidth: false, fetch, fetch16, fetch32);
            string mnemonic = opcode == 0x00
                ? reg switch { 0 => "SLDT", 1 => "STR", 2 => "LLDT", 3 => "LTR", 4 => "VERR", 5 => "VERW", _ => "DB" }
                : reg switch { 0 => "SGDT", 1 => "SIDT", 2 => "LGDT", 3 => "LIDT", 4 => "SMSW", 6 => "LMSW", 7 when is486 => "INVLPG", _ => "DB" };
            if (opcode == 0x01 && (reg is 0 or 1 or 2 or 3 or 7) && modRm >= 0xC0) mnemonic = "DB";
            string decoded = mnemonic == "DB" ? $"DB $0F,${opcode:X2},${modRm:X2}" : $"{mnemonic} {rm}";
            return new(bytes, prefixes.Count == 0 ? decoded : $"{string.Join(' ', prefixes)} {decoded}");
        }
        if (opcode is 0x02 or 0x03)
        {
            byte modRm = fetch();
            string source = FormatRm(modRm, address32, operand32: false, byteWidth: false, fetch, fetch16, fetch32);
            string decoded = $"{(opcode == 0x02 ? "LAR" : "LSL")} {Reg((modRm >> 3) & 7, operand32)},{source}";
            return new(bytes, prefixes.Count == 0 ? decoded : $"{string.Join(' ', prefixes)} {decoded}");
        }
        if (opcode is 0x20 or 0x21 or 0x22 or 0x23 or 0x24 or 0x26)
        {
            byte modRm = fetch();
            int special = (modRm >> 3) & 7, general = modRm & 7;
            bool valid = modRm >= 0xC0 && (opcode switch
            {
                0x20 or 0x22 => special is 0 or 2 or 3,
                0x21 or 0x23 => special is 0 or 1 or 2 or 3 or 6 or 7,
                _ => special is 6 or 7 || is486 && special is 3 or 4 or 5
            });
            string kind = opcode is 0x20 or 0x22 ? "CR" : opcode is 0x21 or 0x23 ? "DR" : "TR";
            string specialRegister = $"{kind}{special}";
            string decoded = !valid ? $"DB $0F,${opcode:X2},${modRm:X2}"
                : opcode is 0x20 or 0x21 or 0x24 ? $"MOV {Registers32[general]},{specialRegister}"
                : $"MOV {specialRegister},{Registers32[general]}";
            return new(bytes, prefixes.Count == 0 ? decoded : $"{string.Join(' ', prefixes)} {decoded}");
        }
        if (opcode is 0xB2 or 0xB4 or 0xB5)
        {
            byte modRm = fetch();
            string source = FormatRm(modRm, address32, operand32, false, fetch, fetch16, fetch32);
            string mnemonic = opcode == 0xB2 ? "LSS" : opcode == 0xB4 ? "LFS" : "LGS";
            string decoded = modRm >= 0xC0 ? $"DB $0F,${opcode:X2},${modRm:X2}"
                : $"{mnemonic} {Reg((modRm >> 3) & 7, operand32)},{source}";
            return new(bytes, prefixes.Count == 0 ? decoded : $"{string.Join(' ', prefixes)} {decoded}");
        }
        if (opcode == 0xAF || opcode is 0xB6 or 0xB7 or 0xBE or 0xBF || is486 && opcode is 0xB0 or 0xB1 or 0xC0 or 0xC1)
        {
            byte modRm = fetch();
            int reg = (modRm >> 3) & 7;
            bool byteSource = opcode is 0xB0 or 0xB6 or 0xBE or 0xC0;
            bool sourceOperand32 = opcode is 0xAF or 0xB1 or 0xC1 && operand32;
            string source = FormatRm(modRm, address32, sourceOperand32, byteSource, fetch, fetch16, fetch32);
            string mnemonic = opcode switch { 0xAF => "IMUL", 0xB6 or 0xB7 => "MOVZX", 0xBE or 0xBF => "MOVSX", 0xB0 or 0xB1 => "CMPXCHG", _ => "XADD" };
            string decoded = opcode is 0xB0 or 0xB1 or 0xC0 or 0xC1
                ? $"{mnemonic} {source},{(byteSource ? Registers8[reg] : Reg(reg, operand32))}"
                : $"{mnemonic} {Reg(reg, operand32)},{source}";
            return new(bytes, prefixes.Count == 0 ? decoded : $"{string.Join(' ', prefixes)} {decoded}");
        }
        if (opcode is 0xA4 or 0xA5 or 0xAC or 0xAD)
        {
            byte modRm = fetch();
            string destination = FormatRm(modRm, address32, operand32, byteWidth: false, fetch, fetch16, fetch32);
            string count = opcode is 0xA4 or 0xAC ? $"#${fetch():X2}" : "CL";
            string decoded = $"{(opcode is 0xA4 or 0xA5 ? "SHLD" : "SHRD")} {destination},{Reg((modRm >> 3) & 7, operand32)},{count}";
            return new(bytes, prefixes.Count == 0 ? decoded : $"{string.Join(' ', prefixes)} {decoded}");
        }
        string text;
        if (opcode is >= 0x80 and <= 0x8F)
        {
            int displacement = operand32 ? unchecked((int)fetch32()) : unchecked((short)fetch16());
            text = $"{Conditions[opcode & 15]} ${unchecked(address + (uint)bytes.Count + (uint)displacement):X8}";
        }
        else if (opcode == 0xA2 && is486 && supportsCpuid) text = "CPUID";
        else if (opcode == 0x06) text = "CLTS";
        else if (opcode is 0x08 or 0x09 && is486) text = opcode == 0x08 ? "INVD" : "WBINVD";
        else if (opcode is 0xA0 or 0xA1 or 0xA8 or 0xA9)
            text = $"{(opcode is 0xA0 or 0xA8 ? "PUSH" : "POP")} {(opcode is 0xA0 or 0xA1 ? "FS" : "GS")}";
        else if (opcode is 0xA3 or 0xAB or 0xB3 or 0xBB or 0xBA or 0xBC or 0xBD)
        {
            byte modRm = fetch();
            int reg = (modRm >> 3) & 7;
            string rm = FormatRm(modRm, address32, operand32, false, fetch, fetch16, fetch32);
            if (opcode == 0xBA)
            {
                string? operation = reg switch { 4 => "BT", 5 => "BTS", 6 => "BTR", 7 => "BTC", _ => null };
                text = operation is null ? $"DB $0F,${opcode:X2},${modRm:X2}" : $"{operation} {rm},#${fetch():X2}";
            }
            else if (opcode is 0xBC or 0xBD) text = $"{(opcode == 0xBC ? "BSF" : "BSR")} {Reg(reg, operand32)},{rm}";
            else text = $"{(opcode == 0xA3 ? "BT" : opcode == 0xAB ? "BTS" : opcode == 0xB3 ? "BTR" : "BTC")} {rm},{Reg(reg, operand32)}";
        }
        else if (opcode is >= 0x90 and <= 0x9F)
        {
            byte modRm = fetch();
            text = $"SET{Conditions[opcode & 15][1..]} {FormatRm(modRm, address32, operand32, true, fetch, fetch16, fetch32)}";
        }
        else if (opcode is >= 0xC8 and <= 0xCF && is486) text = $"BSWAP {Registers32[opcode & 7]}";
        else text = $"DB $0F,${opcode:X2}";
        return new(bytes, prefixes.Count == 0 ? text : $"{string.Join(' ', prefixes)} {text}");
    }

    private static string FormatRm(byte modRm, bool address32, bool operand32, bool byteWidth, Func<byte> fetch, Func<ushort> fetch16, Func<uint> fetch32)
    {
        int mod = modRm >> 6, rm = modRm & 7;
        if (mod == 3) return byteWidth ? Registers8[rm] : operand32 ? Registers32[rm] : Registers16[rm];
        int displacement;
        string expression;
        bool direct = false;
        if (!address32)
        {
            if (mod == 0 && rm == 6) { displacement = fetch16(); direct = true; }
            else displacement = mod == 1 ? unchecked((sbyte)fetch()) : mod == 2 ? unchecked((short)fetch16()) : 0;
            if (direct) return $"[${displacement:X4}]";
            expression = mod == 0 ? EffectiveAddress16[rm] : rm == 6 ? "BP" : EffectiveAddress16[rm];
        }
        else
        {
            int scale = 1, index = -1, baseRegister = rm;
            if (rm == 4)
            {
                byte sib = fetch(); scale = 1 << (sib >> 6); index = (sib >> 3) & 7; baseRegister = sib & 7;
                if (index == 4) index = -1;
            }
            if (mod == 0 && baseRegister == 5) { displacement = unchecked((int)fetch32()); direct = index < 0; }
            else displacement = mod == 1 ? unchecked((sbyte)fetch()) : mod == 2 ? unchecked((int)fetch32()) : 0;
            if (direct) return $"[${unchecked((uint)displacement):X8}]";
            expression = baseRegister == 5 && mod == 0 ? string.Empty : EffectiveAddress32[baseRegister];
            if (index >= 0) expression += (expression.Length == 0 ? string.Empty : "+") + EffectiveAddress32[index] + (scale == 1 ? string.Empty : $"*{scale}");
        }
        if (displacement > 0) expression += (expression.Length == 0 ? string.Empty : "+") + $"${displacement:X}";
        else if (displacement < 0) expression += $"-${-(long)displacement:X}";
        return $"[{expression}]";
    }

    private static string Reg(int index, bool operand32) => operand32 ? Registers32[index] : Registers16[index];
    private sealed record DecodedInstruction(List<byte> Bytes, string Text);
}
