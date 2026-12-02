namespace WpfApp4.Emu.Cpu.I8086.Fpu;

/// <summary>
/// Czasy wykonania instrukcji 8087 w taktach zegara (4,77 MHz w IBM PC), wartości typowe (środek przedziału) z karty katalogowej Intel 8087:
/// instrukcje zależne od danych (FPREM, FPTAN, FPATAN, F2XM1, FYL2X…) mają szerokie zakresy, więc to oszacowanie, nie dokładny czas.
/// Dla operandów w pamięci podano czas samej instrukcji bez obliczania adresu efektywnego (EA liczy procesor).
/// </summary>
public static class Fpu8087Timing
{
    private const int Default = 15;

    /// <summary>Typowa liczba taktów wykonania instrukcji <paramref name="esc"/> (D8–DF) z bajtem ModR/M <paramref name="modrm"/>.</summary>
    public static int Cycles(byte esc, byte modrm)
    {
        var y = esc - 0xD8;
        var mod = modrm >> 6;
        var x = (modrm >> 3) & 7;
        var r = modrm & 7;
        return mod == 3 ? Register(y, x, r, modrm) : Memory(y, x);
    }

    /// <summary>
    /// Typowe takty 80387 (zegar = zegar CPU), wg karty katalogowej: FADD ~29, FMUL ~46, FDIV 88, FSQRT ~125, FSIN/FCOS ~300.
    /// Około 3x szybciej niż 8087, bo 387 ma 64-bitowy mnożnik/dzielnik.
    /// </summary>
    public static int Cycles387(byte esc, byte modrm)
    {
        var y = esc - 0xD8;
        var mod = modrm >> 6;
        var x = (modrm >> 3) & 7;
        var r = modrm & 7;
        if (mod != 3)
            return y switch
            {
                0 or 2 or 4 or 6 => x switch { 0 or 4 or 5 => 32, 1 => 46, 2 or 3 => 26, _ => 90 },
                1 or 5 => x switch { 0 => 20, 2 or 3 => 44, 4 or 6 => 100, 5 => 5, _ => 12 },
                _ => x switch { 0 => 45, 2 or 3 => 50, 5 or 7 => 50, 4 => 75, 6 => 200, _ => 30 }
            };
        return y switch
        {
            0 or 4 or 6 => x switch { 0 or 4 or 5 => 29, 1 => 46, 2 or 3 => 24, _ => 91 },
            1 => x switch
            {
                0 => 14, 1 => 18, 2 => 12,
                4 => r switch { 0 or 1 => 22, _ => 24 },
                5 => 24,
                6 => r switch { 0 => 300, 1 => 500, 2 => 450, 3 => 400, 4 => 20, 6 or 7 => 22, _ => 30 },
                7 => r switch { 0 or 5 => 100, 1 => 500, 2 => 125, 3 => 300, 4 => 66, 6 or 7 => 300, _ => 30 },
                _ => 20
            },
            2 => 26,
            5 => x switch { 0 => 18, 2 or 3 => 18, 4 or 5 => 26, _ => 12 },
            3 => x == 4 ? 5 : 20,
            _ => 20
        };
    }

    // Operand w pamięci. Indeks: x = pole „reg” ModR/M.
    private static int Memory(int y, int x) => y switch
    {
        // D8: m32real — FADD FMUL FCOM FCOMP FSUB FSUBR FDIV FDIVR
        0 => x switch { 0 or 4 or 5 => 105, 1 => 118, 2 => 65, 3 => 67, _ => 220 },
        // D9: FLD m32, -, FST m32, FSTP m32, FLDENV, FLDCW, FSTENV, FSTCW
        1 => x switch { 0 => 45, 2 => 87, 3 => 89, 4 => 40, 5 => 10, 6 => 45, 7 => 15, _ => Default },
        // DA: m32int — FIADD FIMUL FICOM FICOMP FISUB FISUBR FIDIV FIDIVR
        2 => x switch { 0 or 4 or 5 => 120, 1 => 130, 2 => 80, 3 => 82, _ => 230 },
        // DB: FILD m32, -, FIST m32, FISTP m32, -, FLD m80, -, FSTP m80
        3 => x switch { 0 => 55, 2 => 86, 3 => 88, 5 => 59, 7 => 55, _ => Default },
        // DC: m64real — FADD FMUL FCOM FCOMP FSUB FSUBR FDIV FDIVR
        4 => x switch { 0 or 4 or 5 => 110, 1 => 138, 2 => 70, 3 => 72, _ => 225 },
        // DD: FLD m64, -, FST m64, FSTP m64, FRSTOR, -, FSAVE, FSTSW m16
        5 => x switch { 0 => 50, 2 or 3 => 100, 4 or 6 => 200, 7 => 15, _ => Default },
        // DE: m16int — FIADD FIMUL FICOM FICOMP FISUB FISUBR FIDIV FIDIVR
        6 => x switch { 0 or 4 or 5 => 125, 1 => 135, 2 => 85, 3 => 87, _ => 235 },
        // DF: FILD m16, -, FIST m16, FISTP m16, FBLD, FILD m64, FBSTP, FISTP m64
        _ => x switch { 0 => 50, 2 => 85, 3 => 87, 4 => 300, 5 => 64, 6 => 530, 7 => 90, _ => Default }
    };

    // Operand rejestrowy.
    private static int Register(int y, int x, int r, byte modrm) => y switch
    {
        // D8: ST,ST(i)
        0 => x switch { 0 or 4 or 5 => 85, 1 => 97, 2 => 45, 3 => 47, _ => 198 },
        1 => x switch
        {
            0 => 20,                                                // FLD ST(i)
            1 => 12,                                                // FXCH
            2 => 13,                                                // FNOP
            4 => r switch { 0 or 1 => 14, 4 => 43, 5 => 18, _ => Default },  // FCHS, FABS, FTST, FXAM
            5 => r switch { 0 => 18, 6 => 14, 3 => 19, _ => 20 },   // FLD1, FLDZ, FLDPI, other constants
            6 => r switch { 0 => 470, 1 => 1000, 2 => 400, 3 => 500, 4 => 40, 6 or 7 => 9, _ => Default }, // F2XM1 FYL2X FPTAN FPATAN FXTRACT FDECSTP FINCSTP
            7 => r switch { 0 => 100, 1 => 850, 2 => 183, 4 => 33, 5 => 35, _ => Default },                  // FPREM FYL2XP1 FSQRT FRNDINT FSCALE
            _ => Default
        },
        // DB: FNENI FNDISI FNCLEX FNINIT
        3 => x == 4 ? 5 : Default,
        // DC: ST(i),ST
        4 => x switch { 0 or 4 or 5 => 85, 1 => 97, 2 => 45, 3 => 47, _ => 198 },
        // DD: FFREE, FST ST(i), FSTP ST(i)
        5 => x switch { 0 => 12, 2 or 3 => 20, _ => Default },
        // DE: FADDP FMULP FCOMP FCOMPP FSUBP FSUBRP FDIVP FDIVRP
        6 => x switch { 0 or 4 or 5 => 90, 1 => 101, 3 => 50, 2 => 47, _ => 202 },
        // DF: FSTSW AX
        7 => x == 4 ? 15 : Default,
        _ => Default
    };
}
