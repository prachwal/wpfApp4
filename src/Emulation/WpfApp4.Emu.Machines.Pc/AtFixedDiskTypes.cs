using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Tabela typów dysku stałego BIOS-u IBM AT 5170 (ROM F000:E401, wpisy po 16 B; typ 1 = 306/4/17, typ 2 = 615/4/17, …, typ 14).
/// BIOS po POST sprawdza ostatni cylinder zadeklarowanej geometrii, więc typ w CMOS 12h musi odpowiadać obrazowi:
/// przy typie 2 obraz 306-cylindrowy daje błąd 1790 (Disk 0 error), bo cylinder 614 nie istnieje.
/// Geometria spoza tabeli: typ 47 z tabelą użytkownika w CMOS (<see cref="Cmos146818.SetFixedDiskUserType"/>).
/// </summary>
public static class AtFixedDiskTypes
{
    /// <summary>Typ 47: geometria w CMOS (1Bh–23h), dla obrazów spoza tabeli BIOS-u.</summary>
    public const byte UserDefinedType = 47;

    /// <summary>Typ CMOS, gdy obraz jest zadeklarowany, ale jego geometria nieznana.</summary>
    public const byte FallbackType = 2;

    // Cylindry i głowice typów 1..14; sektorów na ścieżkę w tej tabeli zawsze 17.
    private static readonly (int Cylinders, int Heads)[] Types =
    [
        (306, 4), (615, 4), (615, 6), (940, 8), (940, 6), (615, 4), (462, 8),
        (733, 5), (900, 15), (820, 3), (855, 5), (855, 7), (306, 8), (733, 7),
    ];

    /// <summary>Typy 1..14 tabeli BIOS-u z geometrią (sektorów na ścieżkę zawsze 17).</summary>
    public static IEnumerable<(byte Type, int Cylinders, int Heads)> Table => Types.Select((t, i) => ((byte)(i + 1), t.Cylinders, t.Heads));

    /// <summary>Numer typu (1..14) o dokładnie takiej geometrii, albo 0 gdy takiego nie ma.</summary>
    public static byte TypeFor(int cylinders, int heads, int sectorsPerTrack)
    {
        if (sectorsPerTrack != 17) return 0;
        for (var i = 0; i < Types.Length; i++)
        {
            if (Types[i].Cylinders == cylinders && Types[i].Heads == heads) return (byte)(i + 1);
        }

        return 0;
    }

    /// <summary>Największy typ (1..14) z tabeli BIOS-u 5170 mieszczący się w geometrii obrazu (te same głowice i 17 sektorów), albo 0.</summary>
    public static byte BestFitTypeFor(int cylinders, int heads, int sectorsPerTrack)
    {
        if (sectorsPerTrack != 17) return 0;
        byte bestType = 0;
        int bestCylinders = 0;
        for (var i = 0; i < Types.Length; i++)
        {
            if (Types[i].Heads == heads && Types[i].Cylinders <= cylinders && Types[i].Cylinders > bestCylinders)
            {
                bestCylinders = Types[i].Cylinders;
                bestType = (byte)(i + 1);
            }
        }

        return bestType;
    }

    /// <summary>Zapisuje w CMOS typ z tabeli, gdy geometria w niej jest; inaczej typ 47 z tabelą użytkownika (lub najlepszy typ 1..14, gdy <paramref name="allowUserType47"/> == false).</summary>
    public static void WriteCmos(Cmos146818 cmos, int cylinders, int heads, int sectorsPerTrack, bool allowUserType47 = true)
    {
        ArgumentNullException.ThrowIfNull(cmos);
        byte type = TypeFor(cylinders, heads, sectorsPerTrack);
        if (type == 0 && !allowUserType47)
        {
            type = BestFitTypeFor(cylinders, heads, sectorsPerTrack);
        }

        if (type == 0)
        {
            cmos.SetFixedDiskUserType(cylinders, heads, sectorsPerTrack);
            return;
        }

        cmos.SetFixedDiskType((byte)(type << 4));
    }
}
