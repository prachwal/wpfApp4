using System.Text;

namespace WpfApp4.Emu.Media.Commodore;

/// <summary>Zamiana PETSCII na tekst do podglądu: litery i cyfry jak w ASCII, kody sterujące jako {nazwa}, grafika jako „·”.</summary>
public static class Petscii
{
    private static readonly Dictionary<byte, string> Controls = new()
    {
        [0x05] = "{wht}", [0x0D] = "\n", [0x11] = "{down}", [0x12] = "{rvs}", [0x13] = "{home}", [0x14] = "{del}", [0x1C] = "{red}", [0x1D] = "{right}", [0x1E] = "{grn}", [0x1F] = "{blu}",
        [0x81] = "{orng}", [0x8D] = "\n", [0x90] = "{blk}", [0x91] = "{up}", [0x92] = "{rvof}", [0x93] = "{clr}", [0x94] = "{inst}", [0x95] = "{brn}", [0x96] = "{lred}",
        [0x97] = "{dgry}", [0x98] = "{mgry}", [0x99] = "{lgrn}", [0x9A] = "{lblu}", [0x9B] = "{lgry}", [0x9C] = "{pur}", [0x9D] = "{left}", [0x9E] = "{yel}", [0x9F] = "{cyn}",
    };

    public static char ToChar(byte code) => code switch
    {
        0x5C => '£', 0x5E => '↑', 0x5F => '←',
        >= 0x20 and <= 0x5B or 0x5D => (char)code,
        >= 0xC1 and <= 0xDA => (char)(code - 0xC1 + 'A'),   // litery z Shiftem
        >= 0x61 and <= 0x7A => (char)(code - 0x61 + 'a'),   // tryb małych liter
        _ => '·',
    };

    /// <summary>Nazwa pliku (bez dopełnienia $A0): tylko znaki do wyświetlenia, bez sekwencji sterujących.</summary>
    public static string Name(ReadOnlySpan<byte> name)
    {
        var text = new StringBuilder(name.Length);
        foreach (var code in name)
        {
            if (code == 0xA0) break;
            text.Append(ToChar(code));
        }

        return text.ToString();
    }

    /// <summary>Tekst z kodami sterującymi (np. plik SEQ): CR = nowa linia, kolory i kursory jako {nazwa}.</summary>
    public static string Text(ReadOnlySpan<byte> data)
    {
        var text = new StringBuilder(data.Length);
        foreach (var code in data) text.Append(Controls.TryGetValue(code, out var control) ? control : ToChar(code).ToString());
        return text.ToString();
    }
}
