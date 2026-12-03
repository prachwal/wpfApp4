namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Tabela typów dysku stałego BIOS-u IBM AT 5170 (ROM F000:E401, wpisy po 16 B; typ 1 = 306/4/17, typ 2 = 615/4/17, …, typ 14).
/// BIOS po POST sprawdza ostatni cylinder zadeklarowanej geometrii, więc typ w CMOS 12h musi odpowiadać obrazowi:
/// przy typie 2 obraz 306-cylindrowy daje błąd 1790 (Disk 0 error), bo cylinder 614 nie istnieje.
/// </summary>
public static class AtFixedDiskTypes
{
    /// <summary>Domyślny typ CMOS dla obrazu, którego geometria nie jest w tabeli (dotąd stały typ 2).</summary>
    public const byte FallbackType = 2;

    // Cylindry i głowice typów 1..14; sektorów na ścieżkę w tej tabeli zawsze 17.
    private static readonly (int Cylinders, int Heads)[] Types =
    [
        (306, 4), (615, 4), (615, 6), (940, 8), (940, 6), (615, 4), (462, 8),
        (733, 5), (900, 15), (820, 3), (855, 5), (855, 7), (306, 8), (733, 7),
    ];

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
}
