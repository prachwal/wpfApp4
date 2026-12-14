namespace WpfApp4.Modules.Pc.Services;

internal static class PcX87Disassembler
{
    private static readonly string[] RealArithmetic = ["FADD", "FMUL", "FCOM", "FCOMP", "FSUB", "FSUBR", "FDIV", "FDIVR"];
    private static readonly string[] IntegerArithmetic = ["FIADD", "FIMUL", "FICOM", "FICOMP", "FISUB", "FISUBR", "FIDIV", "FIDIVR"];

    public static string Decode(byte opcode, byte modRm, string memoryOperand, bool is286, bool is387)
    {
        int group = (modRm >> 3) & 7, index = modRm & 7;
        if (modRm < 0xC0)
        {
            string? mnemonic = opcode switch
            {
                0xD8 or 0xDC => RealArithmetic[group],
                0xDA or 0xDE => IntegerArithmetic[group],
                0xD9 => group switch { 0 => "FLD", 2 => "FST", 3 => "FSTP", 4 => "FLDENV", 5 => "FLDCW", 6 => "FNSTENV", 7 => "FNSTCW", _ => null },
                0xDB => group switch { 0 => "FILD", 2 => "FIST", 3 => "FISTP", 5 => "FLD", 7 => "FSTP", _ => null },
                0xDD => group switch { 0 => "FLD", 2 => "FST", 3 => "FSTP", 4 => "FRSTOR", 6 => "FNSAVE", 7 => "FNSTSW", _ => null },
                0xDF => group switch { 0 or 5 => "FILD", 2 => "FIST", 3 or 7 => "FISTP", 4 => "FBLD", 6 => "FBSTP", _ => null },
                _ => null
            };
            if (mnemonic is null) return $"DB ${opcode:X2},${modRm:X2}";
            string size = opcode switch
            {
                0xD8 or 0xDA => "DWORD",
                0xDC => "QWORD",
                0xDE => "WORD",
                0xD9 => group is 0 or 2 or 3 ? "DWORD" : group is 5 or 7 ? "WORD" : string.Empty,
                0xDB => group is 5 or 7 ? "TBYTE" : "DWORD",
                0xDD => group is 0 or 2 or 3 ? "QWORD" : group == 7 ? "WORD" : string.Empty,
                0xDF => group is 4 or 6 ? "TBYTE" : group is 5 or 7 ? "QWORD" : "WORD",
                _ => string.Empty
            };
            return $"{mnemonic} {(size.Length == 0 ? string.Empty : size + " PTR ")}{memoryOperand}";
        }

        string st = $"ST({index})";
        if (opcode == 0xD8)
            return group is 2 or 3 ? $"{RealArithmetic[group]} {st}" : $"{RealArithmetic[group]} ST(0),{st}";
        if (opcode is 0xDC or 0xDE)
        {
            if (opcode == 0xDE && modRm == 0xD9) return "FCOMPP";
            if (group is 2 or 3) return $"DB ${opcode:X2},${modRm:X2}";
            string operation = group switch { 0 => "FADD", 1 => "FMUL", 4 => "FSUBR", 5 => "FSUB", 6 => "FDIVR", _ => "FDIV" };
            return $"{operation}{(opcode == 0xDE ? "P" : string.Empty)} {st},ST(0)";
        }
        if (opcode == 0xD9)
        {
            if (group == 0) return $"FLD {st}";
            if (group == 1) return $"FXCH {st}";
            string? name = modRm switch
            {
                0xD0 => "FNOP", 0xE0 => "FCHS", 0xE1 => "FABS", 0xE4 => "FTST", 0xE5 => "FXAM",
                0xE8 => "FLD1", 0xE9 => "FLDL2T", 0xEA => "FLDL2E", 0xEB => "FLDPI", 0xEC => "FLDLG2", 0xED => "FLDLN2", 0xEE => "FLDZ",
                0xF0 => "F2XM1", 0xF1 => "FYL2X", 0xF2 => "FPTAN", 0xF3 => "FPATAN", 0xF4 => "FXTRACT",
                0xF5 when is387 => "FPREM1", 0xF6 => "FDECSTP", 0xF7 => "FINCSTP", 0xF8 => "FPREM", 0xF9 => "FYL2XP1",
                0xFA => "FSQRT", 0xFB when is387 => "FSINCOS", 0xFC => "FRNDINT", 0xFD => "FSCALE",
                0xFE when is387 => "FSIN", 0xFF when is387 => "FCOS", _ => null
            };
            return name ?? $"DB ${opcode:X2},${modRm:X2}";
        }
        if (opcode == 0xDB)
            return modRm switch { 0xE0 => "FENI", 0xE1 => "FDISI", 0xE2 => "FNCLEX", 0xE3 => "FNINIT", 0xE4 when is286 || is387 => "FSETPM", _ => $"DB ${opcode:X2},${modRm:X2}" };
        if (opcode == 0xDD)
        {
            string? name = group switch { 0 => "FFREE", 2 => "FST", 3 => "FSTP", 4 when is387 => "FUCOM", 5 when is387 => "FUCOMP", _ => null };
            return name is null ? $"DB ${opcode:X2},${modRm:X2}" : $"{name} {st}";
        }
        if (opcode == 0xDA && modRm == 0xE9 && is387) return "FUCOMPP";
        if (opcode == 0xDF && modRm == 0xE0) return "FNSTSW AX";
        return $"DB ${opcode:X2},${modRm:X2}";
    }
}
