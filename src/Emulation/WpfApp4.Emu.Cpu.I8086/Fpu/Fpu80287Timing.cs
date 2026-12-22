namespace WpfApp4.Emu.Cpu.I8086.Fpu;

/// <summary>Typical NPX clocks from Intel 80286/80287 Programmer's Reference, table 2-14.
/// Operand transfers and bus contention are not included. Multiply precision depends on the
/// actual significands; the control precision is used as an estimate here. Save/restore use a
/// provisional 200-clock estimate because the manual specifies transfer-dependent time.</summary>
internal static class Fpu80287Timing
{
    public static int Cycles(byte esc, byte modrm, int precision)
    {
        var y = esc - 0xD8;
        var x = (modrm >> 3) & 7;
        var r = modrm & 7;
        if ((modrm >> 6) != 3)
            return y switch
            {
                0 => x switch { 0 or 4 => 105, 5 => 105, 1 => 118, 2 => 65, 3 => 68, 6 => 220, _ => 221 },
                1 => x switch { 0 => 43, 2 => 87, 3 => 89, 4 => 40, 5 => 10, 6 => 45, 7 => 15, _ => 15 },
                2 => x switch { 0 or 4 or 5 => 125, 1 => 136, 2 => 85, 3 => 87, 6 => 236, _ => 237 },
                3 => x switch { 0 => 56, 2 => 88, 3 => 90, 5 => 57, 7 => 55, _ => 15 },
                4 => x switch { 0 or 4 or 5 => 110, 1 => precision == 0 ? 120 : 161, 2 => 70, 3 => 72, 6 => 225, _ => 226 },
                5 => x switch { 0 => 46, 2 => 100, 3 => 102, 4 or 6 => 200, 7 => 15, _ => 15 },
                6 => x switch { 0 or 4 or 5 => 120, 1 => 130, 2 => 80, 3 => 82, _ => 230 },
                _ => x switch { 0 => 50, 2 => 86, 3 => 88, 4 => 300, 5 => 64, 6 => 530, 7 => 100, _ => 15 }
            };

        return y switch
        {
            0 => x switch { 0 or 4 => 85, 5 => 87, 1 => precision == 0 ? 97 : 138, 2 => 45, 3 => 47, 6 => 198, _ => 199 },
            4 => x switch { 0 or 5 => 85, 4 => 87, 1 => precision == 0 ? 97 : 138, 6 => 199, _ => 198 },
            1 => x switch
            {
                0 => 20, 1 => 12, 2 => 13,
                4 => r switch { 0 => 15, 1 => 14, 4 => 42, 5 => 17, _ => 15 },
                5 => r switch { 0 => 18, 1 => 19, 2 => 18, 3 => 19, 4 => 21, 5 => 20, 6 => 14, _ => 15 },
                6 => r switch { 0 => 500, 1 => 950, 2 => 450, 3 => 650, 4 => 50, 6 or 7 => 9, _ => 15 },
                7 => r switch { 0 => 125, 1 => 850, 2 => 183, 4 => 45, 5 => 35, _ => 15 },
                _ => 15
            },
            3 => 5,
            5 => x switch { 0 => 11, 2 => 18, 3 => 20, _ => 15 },
            6 => x switch { 0 or 4 or 5 => 90, 1 => precision == 0 ? 100 : 142, 3 => 50, 2 => 47, 6 => 203, _ => 202 },
            _ => 15
        };
    }
}
