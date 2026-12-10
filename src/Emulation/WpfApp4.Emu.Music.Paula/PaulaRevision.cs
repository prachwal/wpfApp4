using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Music.Paula;

/// <summary>Wspólne ustawienia rewizji układu Paula (filtr LED A500/A1200) i odczyt rejestrów diagnostycznych.</summary>
internal static class PaulaRevision
{
    public const string Auto = "Auto";
    public const string A500 = "A500 (Filtr LED)";
    public const string A1200 = "A1200 (Bez filtra)";

    public static IReadOnlyList<string> Available { get; } = [Auto, A500, A1200];

    public static bool ResolveFilter(string revision, bool songFilter) => revision switch
    {
        A500 => true,
        A1200 => false,
        _ => songFilter,
    };

    public static IReadOnlyList<(string Name, byte Value)> ReadRegisters(AmigaPaulaAudio paula)
    {
        var registers = new (string Name, byte Value)[10];
        for (int ch = 0; ch < 4; ch++)
        {
            (ushort period, byte volume) = paula.GetChannelState(ch);
            registers[ch] = ($"AUD{ch}PER", unchecked((byte)period));
            registers[4 + ch] = ($"AUD{ch}VOL", volume);
        }

        registers[8] = ("DMACON", unchecked((byte)paula.Dmacon));
        registers[9] = ("FILTER", paula.FilterEnabled ? (byte)1 : (byte)0);
        return registers;
    }
}
