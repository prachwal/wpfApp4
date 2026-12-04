using System.Globalization;

namespace WpfApp4.Emu.Machines.Pc.Mapping;

/// <summary>
/// AT RAM split (linear model, no remap): conventional = min(RAM, 640 KB), extended = RAM - 1 MB (max 15 MB), the rest above 16 MiB.
/// Used by the CMOS bytes 15h-18h, the switch summary and the designer.
/// </summary>
public sealed record PcMemoryLayout(int ConventionalKb, int ExtendedKb, int Above16MiBKb = 0)
{
    public const int ConventionalLimitKb = 640;
    public const int HighMemoryStartKb = 1024;
    public const int Above16MiBStartKb = 16 * 1024;
    public const int MaxExtendedKb = 15 * 1024;

    public static PcMemoryLayout For(int ramKb) => new(
        Math.Min(ramKb, ConventionalLimitKb),
        Math.Clamp(ramKb - HighMemoryStartKb, 0, MaxExtendedKb),
        Math.Max(0, ramKb - Above16MiBStartKb));

    /// <summary>UI label, e.g. "2 MB (640 KB + 1 MB rozszerzonej)", "640 KB". Polish literals as in the source; localisation belongs to stage D.</summary>
    public static string Label(int ramKb)
    {
        if (ramKb < HighMemoryStartKb) return $"{ramKb} KB";
        var layout = For(ramKb);
        var description = layout.ExtendedKb == 0
            ? $"{layout.ConventionalKb} KB, bez rozszerzonej"
            : $"{layout.ConventionalKb} KB + {Megabytes(layout.ExtendedKb)} rozszerzonej";
        if (layout.Above16MiBKb > 0) description += $" + {Megabytes(layout.Above16MiBKb)} powyżej 16 MB";
        return $"{Megabytes(ramKb)} ({description})";
    }

    private static string Megabytes(int kb) => $"{(kb / 1024.0).ToString("0.##", CultureInfo.GetCultureInfo("pl-PL"))} MB";
}
