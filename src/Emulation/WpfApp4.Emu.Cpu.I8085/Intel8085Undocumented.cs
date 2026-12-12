using System.Numerics;
using System.Runtime.CompilerServices;
namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>
/// Nieudokumentowane opkody 8085 wpisane do tabeli zamiast aliasów 8080: DSUB, ARHL, RDEL, LDHI, LDSI, SHLX, LHLX,
/// JNK, JK i RSTV. Kodowanie i stany T zgodne z: MAME <c>i8085.cpp</c> (tabela <c>lut_cycles_8085</c>) oraz
/// „Undocumented 8085 Instructions" (tłumaczenie badań realnego układu, electronicerror.blogspot.com, 4.08.2007,
/// na podstawie japońskich testów chipu). Nieudokumentowane flagi: V (nadmiar U2) leży na bicie 1 rejestru flag
/// (w miejscu stałej jedynki 8080), K (X5) na bicie 5; instrukcje dokumentowane zachowują układ flag 8080.
/// Niepewne wobec rozbieżności źródeł, odnotowane przy instrukcjach: wpływ DSUB na K (źródła się różnią, K bez zmian),
/// V przy RDEL (przyjęte za MAME), brak flag przy LDHI/LDSI (za MAME; tłumaczenie wspomina „setting flags").
/// </summary>
public sealed partial class Intel8085Cpu
{
    private const byte Overflow = 0x02, KFlag = 0x20;
    private const byte Sign = Intel8080Config.Sign, Zero = Intel8080Config.Zero,
        AuxiliaryCarry = Intel8080Config.AuxiliaryCarry, Parity = Intel8080Config.Parity, Carry = Intel8080Config.Carry;

    // DSUB (08h, 10T): HL = HL - BC w U2. Flagi z bajtu wysokiego: S, P, AC (pożyczka z bitu 3), CY (pożyczka z bitu 15),
    // V (nadmiar U2 od liczników różnoznakowych); Z od wyniku 16-bitowego. K bez zmian.
    public static int Dsub(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        var oldH = s.R.H;
        int l = s.R.L - s.R.C;
        int lo = l & 0xFF;
        int h = s.R.H - s.R.B - ((l >> 8) & 1);
        int hi = h & 0xFF;
        s.R.L = (byte)lo;
        s.R.H = (byte)hi;
        var flags = (byte)((hi & 0x80) != 0 ? Sign : 0);
        if ((hi | lo) == 0) flags |= Zero;
        if ((BitOperations.PopCount((uint)hi) & 1) == 0) flags |= Parity;
        if (h < 0) flags |= Carry;
        if (((oldH ^ s.R.B) & (oldH ^ hi) & 0x80) != 0) flags |= Overflow;
        if (((oldH ^ s.R.B ^ hi) & 0x10) != 0) flags |= AuxiliaryCarry;
        s.Flags = flags;
        return 0;
    }

    // ARHL (10h, 7T): przesunięcie HL w prawo arytmetyczne; bit 15 zachowany, CY = stary bit 0; inne flagi bez zmian.
    public static int Arhl(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        var hl = (s.R.H << 8) | s.R.L;
        s.Flags = (byte)((s.Flags & ~Carry) | (hl & 1));
        hl = (hl & 0x8000) | (hl >> 1);
        s.R.H = (byte)(hl >> 8);
        s.R.L = (byte)hl;
        return 0;
    }

    // RDEL (18h, 10T): obrót DE w lewo przez CY: CY = stary bit 15, bit 0 = stary CY.
    // V (za MAME, niezweryfikowane z układem): ustawione, gdy nowy bit 15 różni się od nowego CY.
    public static int Rdel(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        int de = s.GetPair(1);
        var oldCarry = s.Flags & Carry;
        var newCarry = (de >> 15) & 1;
        de = ((de << 1) | oldCarry) & 0xFFFF;
        s.SetPair(1, (ushort)de);
        var flags = (byte)((s.Flags & ~(Carry | Overflow)) | newCarry);
        if ((((de >> 15) ^ newCarry) & 1) != 0) flags |= Overflow;
        s.Flags = flags;
        return 0;
    }

    // LDHI (28h, 10T): DE = HL + nn (bez rozszerzenia znaku); flagi bez zmian (za MAME).
    public static int Ldhi(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        s.SetPair(1, (ushort)(s.HL + s.FetchByte()));
        return 0;
    }

    // LDSI (38h, 10T): DE = SP + nn; flagi bez zmian (za MAME).
    public static int Ldsi(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        s.SetPair(1, (ushort)(s.SP + s.FetchByte()));
        return 0;
    }

    // SHLX (D9h, 10T): zapis HL pod [DE].
    public static int Shlx(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        int de = s.GetPair(1);
        s.Bus.Write((ushort)de, s.R.L);
        s.Bus.Write((ushort)(de + 1), s.R.H);
        return 0;
    }

    // LHLX (EDh, 10T): odczyt HL z [DE].
    public static int Lhlx(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        int de = s.GetPair(1);
        s.R.L = s.Bus.Read((ushort)de);
        s.R.H = s.Bus.Read((ushort)(de + 1));
        return 0;
    }

    // RSTV (CBh, 6T bez skoku, 12T ze skokiem): gdy V, zachowanie jak RST 8 (wektor 0040h).
    public static int Rstv(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        if ((s.Flags & Overflow) == 0) return 0;
        s.Push((ushort)s.ProgramCounter);
        s.ProgramCounter = 0x40;
        return 6;
    }

    // JNK (DDh, 7T bez skoku, 10T ze skokiem): skok, gdy K wyzerowane.
    public static int Jnk(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        var address = s.FetchWord();
        if ((s.Flags & KFlag) != 0) return 0;
        s.ProgramCounter = address;
        return 3;
    }

    // JK (FDh, 7T bez skoku, 10T ze skokiem): skok, gdy K ustawione.
    public static int Jk(Intel8080Cpu c)
    {
        var s = (Intel8085Cpu)c;
        var address = s.FetchWord();
        if ((s.Flags & KFlag) == 0) return 0;
        s.ProgramCounter = address;
        return 3;
    }
}
