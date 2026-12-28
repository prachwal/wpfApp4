using System.Globalization;
using System.Text;

namespace WpfApp4.Emu.Cpu.M68000;

/// <summary>Static MC68000 disassembler for debugger listings.</summary>
public static class Disassembler68000
{
    private static readonly string[] Conditions = ["T", "F", "HI", "LS", "CC", "CS", "NE", "EQ", "VC", "VS", "PL", "MI", "GE", "LT", "GT", "LE"];

    public static (string Text, int Length) Decode(uint pc, Func<uint, byte> readByte)
    {
        ArgumentNullException.ThrowIfNull(readByte);
        var start = pc & 0x00FF_FFFF;
        var cursor = start;
        byte Fetch8() { var value = readByte(cursor); cursor = (cursor + 1) & 0x00FF_FFFF; return value; }
        ushort Fetch16() => (ushort)(Fetch8() << 8 | Fetch8());
        uint Fetch32() => (uint)(Fetch16() << 16 | Fetch16());
        var op = Fetch16();
        var sizeCode = (op >> 6) & 3;
        var size = sizeCode switch { 0 => 1, 1 => 2, 2 => 4, _ => 0 };
        var mnemonic = "???";
        var operands = string.Empty;

        if ((op & 0xF000) == 0x6000)
        {
            var condition = (op >> 8) & 15;
            var displacement = (int)(sbyte)op;
            var branchBase = cursor;
            if ((byte)op == 0)
            {
                displacement = (short)Fetch16();
                branchBase = cursor;
            }
            else if ((byte)op == 0xFF) displacement = (int)Fetch32();
            mnemonic = condition == 0 ? "BRA" : condition == 1 ? "BSR" : "B" + Conditions[condition];
            operands = $"${(branchBase + displacement) & 0x00FF_FFFF:X6}";
            if ((byte)op == 0) mnemonic += ".W";
            else if ((byte)op == 0xFF) mnemonic += ".L";
            else mnemonic += ".S";
        }
        else if ((op & 0xF100) == 0x7000)
        {
            mnemonic = "MOVEQ"; operands = $"#${(byte)op:X2},D{(op >> 9) & 7}";
        }
        else if ((op & 0xF000) == 0x1000 || (op & 0xF000) == 0x2000 || (op & 0xF000) == 0x3000)
        {
            size = (op >> 12) switch { 1 => 1, 3 => 2, _ => 4 };
            var source = EffectiveAddress(op & 0x3F, size, ref cursor, readByte);
            var destinationMode = (op >> 6) & 7;
            var destinationReg = (op >> 9) & 7;
            if (destinationMode == 1)
            {
                mnemonic = size == 2 ? "MOVEA.W" : "MOVEA.L";
                operands = $"{source},A{destinationReg}";
            }
            else
            {
                mnemonic = "MOVE" + SizeSuffix(size);
                operands = $"{source},{EffectiveAddress(destinationMode << 3 | destinationReg, size, ref cursor, readByte)}";
            }
        }
        else if ((op & 0xFFC0) == 0x4E80 || (op & 0xFFC0) == 0x4EC0)
        {
            mnemonic = (op & 0x0040) == 0 ? "JSR" : "JMP";
            operands = EffectiveAddress(op & 0x3F, 4, ref cursor, readByte);
        }
        else if ((op & 0xFFF0) == 0x4E40) { mnemonic = "TRAP"; operands = $"#${op & 15:X1}"; }
        else if ((op & 0xFFF8) == 0x4E50) { mnemonic = "LINK"; operands = $"A{op & 7},#${Fetch16():X4}"; }
        else if ((op & 0xFFF8) == 0x4808) { mnemonic = "LINK.L"; operands = $"A{op & 7},#${Fetch32():X8}"; }
        else if ((op & 0xFFF8) == 0x4E58) { mnemonic = "UNLK"; operands = $"A{op & 7}"; }
        else if ((op & 0xFFF8) == 0x4E60) { mnemonic = "MOVE"; operands = $"A{op & 7},USP"; }
        else if ((op & 0xFFF8) == 0x4E68) { mnemonic = "MOVE"; operands = $"USP,A{op & 7}"; }
        else if (op == 0x4E74) { mnemonic = "RTD"; operands = $"#${Fetch16():X4}"; }
        else if (op is 0x4E7A or 0x4E7B)
        {
            var ext = Fetch16();
            var reg = ((ext >> 12) & 0xF) is var r && r < 8 ? $"D{r}" : $"A{r - 8}";
            var rc = (ext & 0x0FFF) switch
            {
                0x000 => "SFC", 0x001 => "DFC", 0x002 => "CACR",
                0x800 => "USP", 0x801 => "VBR", 0x802 => "CAAR",
                0x803 => "MSP", 0x804 => "ISP",
                var code => $"#${code:X3}"
            };
            mnemonic = "MOVEC";
            operands = op == 0x4E7A ? $"{rc},{reg}" : $"{reg},{rc}";
        }
        else if ((op & 0xFFF8) == 0x49C0) { mnemonic = "EXTB.L"; operands = $"D{op & 7}"; }
        else if ((op & 0xFFC0) == 0x42C0) { mnemonic = "MOVE"; operands = $"CCR,{EffectiveAddress(op & 0x3F, 2, ref cursor, readByte)}"; }
        else if ((op & 0xFFC0) == 0x4C00)
        {
            var ext = Fetch16();
            var signed = (ext & 0x0800) != 0;
            var size64 = (ext & 0x0400) != 0;
            var dl = (ext >> 12) & 7;
            var dh = ext & 7;
            var ea = EffectiveAddress(op & 0x3F, 4, ref cursor, readByte);
            mnemonic = signed ? "MULS.L" : "MULU.L";
            operands = size64 ? $"{ea},D{dh}:D{dl}" : $"{ea},D{dl}";
        }
        else if ((op & 0xFFC0) == 0x4C40)
        {
            var ext = Fetch16();
            var signed = (ext & 0x0800) != 0;
            var size64 = (ext & 0x0400) != 0;
            var dq = (ext >> 12) & 7;
            var dr = ext & 7;
            var ea = EffectiveAddress(op & 0x3F, 4, ref cursor, readByte);
            if (!size64 && dr != dq)
            {
                mnemonic = signed ? "DIVSL.L" : "DIVUL.L";
                operands = $"{ea},D{dr}:D{dq}";
            }
            else
            {
                mnemonic = signed ? "DIVS.L" : "DIVU.L";
                operands = size64 ? $"{ea},D{dr}:D{dq}" : $"{ea},D{dq}";
            }
        }
        else if ((op & 0xF8C0) == 0xE8C0)
        {
            var ext = Fetch16();
            var bfOp = (op >> 8) & 7;
            mnemonic = bfOp switch
            {
                0 => "BFTST", 1 => "BFEXTU", 2 => "BFCHG", 3 => "BFEXTS",
                4 => "BFCLR", 5 => "BFFFO", 6 => "BFSET", _ => "BFINS"
            };
            var ea = EffectiveAddress(op & 0x3F, 1, ref cursor, readByte);
            var off = (ext & 0x0800) != 0 ? $"D{(ext >> 6) & 7}" : $"{(ext >> 6) & 31}";
            var wid = (ext & 0x0020) != 0 ? $"D{ext & 7}" : $"{ext & 31}";
            var field = $"{ea}{{{off}:{wid}}}";
            var reg = $"D{(ext >> 12) & 7}";
            operands = bfOp switch
            {
                1 or 3 or 5 => $"{field},{reg}",
                7 => $"{reg},{field}",
                _ => field
            };
        }
        else if ((op & 0xF0F8) == 0x50F8 && (op & 7) is 2 or 3 or 4)
        {
            var cond = Conditions[(op >> 8) & 15];
            var opmode = op & 7;
            mnemonic = opmode switch
            {
                2 => $"TRAP{cond}.W",
                3 => $"TRAP{cond}.L",
                _ => $"TRAP{cond}"
            };
            operands = opmode switch
            {
                2 => $"#${Fetch16():X4}",
                3 => $"#${Fetch32():X8}",
                _ => string.Empty
            };
        }
        else
        {
            (mnemonic, operands, size) = DecodeSimple(op, size, ref cursor, readByte, Fetch8, Fetch16);
        }

        return (operands.Length == 0 ? mnemonic : $"{mnemonic} {operands}", (int)((cursor - start) & 0x00FF_FFFF));
    }

    public static string Disassemble(uint startPc, int instructionCount, Func<uint, byte> readByte, uint currentPc, IReadOnlySet<uint>? breakpoints = null,
        uint addressMask = 0x00FF_FFFF)
    {
        ArgumentNullException.ThrowIfNull(readByte);
        var listing = new StringBuilder();
        var pc = startPc & addressMask;
        for (var i = 0; i < instructionCount; i++)
        {
            var (text, length) = Decode(pc, readByte);
            var marker = pc == (currentPc & addressMask) ? '>' : breakpoints?.Contains(pc) == true ? '●' : ' ';
            var bytes = new StringBuilder();
            for (var n = 0; n < length; n++)
            {
                if (n != 0) bytes.Append(' ');
                bytes.Append(readByte((pc + (uint)n) & addressMask).ToString("X2", CultureInfo.InvariantCulture));
            }
            _ = listing.AppendLine(CultureInfo.InvariantCulture, $"{marker} ${pc:X6}  {bytes,-23} {text}");
            pc = (pc + (uint)Math.Max(length, 2)) & addressMask;
        }
        return listing.ToString();
    }

    private static (string Mnemonic, string Operands, int Size) DecodeSimple(ushort op, int size, ref uint cursor, Func<uint, byte> read, Func<byte> fetch8, Func<ushort> fetch16)
    {
        if (op == 0x4E71) return ("NOP", "", 2);
        if (op == 0x4E75) return ("RTS", "", 2);
        if (op == 0x4E73) return ("RTE", "", 2);
        if (op == 0x4E77) return ("RTR", "", 2);
        if (op == 0x4E70) return ("RESET", "", 2);
        if (op == 0x4E72) return ("STOP", $"#${fetch16():X4}", 4);
        if (op == 0x4AFC) return ("ILLEGAL", "", 2);
        if ((op & 0xF1C0) == 0x41C0) return ("LEA", $"{EffectiveAddress(op & 0x3F, 4, ref cursor, read)},A{(op >> 9) & 7}", 4);
        if ((op & 0xFFC0) == 0x4840) return ("PEA", EffectiveAddress(op & 0x3F, 4, ref cursor, read), 4);
        if ((op & 0xFF00) == 0x4200 || (op & 0xFF00) == 0x4400 || (op & 0xFF00) == 0x4600 || (op & 0xFF00) == 0x4A00)
        {
            var kind = (op >> 8) & 15;
            var name = kind switch { 2 => "???", 4 => "CLR", 6 => "NOT", 10 => "TST", _ => "???" };
            if ((op & 0xFF00) == 0x4400) name = "NEG";
            if ((op & 0xFF00) == 0x4600) name = "NOT";
            if ((op & 0xFF00) == 0x4A00) name = "TST";
            return (name + SizeSuffix(size), EffectiveAddress(op & 0x3F, Math.Max(size, 1), ref cursor, read), size);
        }
        if ((op & 0xF000) == 0x5000 && ((op >> 6) & 3) != 3)
        {
            var quick = (op >> 9) & 7; if (quick == 0) quick = 8;
            var name = (op & 0x0100) == 0 ? "ADDQ" : "SUBQ";
            return (name + SizeSuffix(size), $"#{quick},{EffectiveAddress(op & 0x3F, size, ref cursor, read)}", size);
        }
        if ((op & 0xF000) == 0x0000 && (op & 0x003F) == 0x003C)
        {
            var kind = (op >> 9) & 7;
            var name = kind switch { 0 => "ORI", 1 => "ANDI", 5 => "EORI", _ => "???" };
            var immediate = size == 1 ? fetch8() : size == 2 ? fetch16() : 0;
            if (size == 4) immediate = (int)((uint)fetch16() << 16 | fetch16());
            var target = (op & 0x40) == 0 ? "CCR" : "SR";
            return (name + SizeSuffix(size), $"#${immediate:X},{target}", size);
        }
        if ((op & 0xF000) == 0xA000) return ($"LINE-A", $"#${op & 0x0FFF:X3}", 2);
        if ((op & 0xF000) == 0xF000) return ($"LINE-F", $"#${op & 0x0FFF:X3}", 2);
        return ("???", "", 2);
    }

    private static string EffectiveAddress(int ea, int size, ref uint cursor, Func<uint, byte> read)
    {
        var mode = ea >> 3; var reg = ea & 7;
        return mode switch
        {
            0 => $"D{reg}", 1 => $"A{reg}", 2 => $"(A{reg})", 3 => $"(A{reg})+", 4 => $"-(A{reg})",
            5 => $"({(short)Fetch16(ref cursor, read):X},A{reg})",
            6 => Index(reg, Fetch16(ref cursor, read)),
            7 when reg == 0 => $"(${(short)Fetch16(ref cursor, read):X}).W",
            7 when reg == 1 => $"(${Fetch32(ref cursor, read):X6}).L",
            7 when reg == 2 => $"({(short)Fetch16(ref cursor, read):X},PC)",
            7 when reg == 3 => Index(-1, Fetch16(ref cursor, read)),
            7 when reg == 4 => $"#${(size == 1 ? Fetch16(ref cursor, read) & 0xFF : size == 2 ? Fetch16(ref cursor, read) : Fetch32(ref cursor, read)):X}",
            _ => "???"
        };
    }

    private static byte Fetch8(ref uint cursor, Func<uint, byte> read)
    {
        var value = read(cursor);
        cursor = (cursor + 1) & 0x00FF_FFFF;
        return value;
    }

    private static ushort Fetch16(ref uint cursor, Func<uint, byte> read) => (ushort)(Fetch8(ref cursor, read) << 8 | Fetch8(ref cursor, read));
    private static uint Fetch32(ref uint cursor, Func<uint, byte> read) => (uint)(Fetch16(ref cursor, read) << 16 | Fetch16(ref cursor, read));

    private static string Index(int addressRegister, ushort extension)
    {
        var index = (extension & 0x8000) == 0 ? $"D{(extension >> 12) & 7}" : $"A{(extension >> 12) & 7}";
        var suffix = (extension & 0x0800) == 0 ? ".W" : ".L";
        var displacement = (sbyte)extension;
        return $"({displacement:+#;-#;0},{(addressRegister < 0 ? "PC" : $"A{addressRegister}")},{index}{suffix})";
    }

    private static string SizeSuffix(int size) => size switch { 1 => ".B", 2 => ".W", 4 => ".L", _ => string.Empty };
}
