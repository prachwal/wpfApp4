namespace WpfApp4.Emu.Machines.Pet;

/// <summary>
/// Zestaw APL generatora 901640-01 (przesunięcie 0xC00), czyli to, co microAPL widzi pod kodami 0x20-0x7E.
/// Odczytany z glifów i z klawiatury: litery APL to kody małych liter, a symbole siedzą pod kodami wielkich liter
/// i znaków przestankowych. Jedna tabela służy do wpisywania i do czytania ekranu.
/// </summary>
public static class AplCharacterSet
{
    // Kolejne kody od 0x20. Małe litery (0x61-0x7A) APL pokazuje jako wielkie.
    private const string Glyphs =
        " ¨)<≤=>]∨∧≠÷,+./"      // 20-2F
        + "0123456789([;×:\\"   // 30-3F
        + "¯⍺⊥∩⌊∊_∇∆⍳∘'⎕∣⊤○"   // 40-4F
        + "⋆?⍴⌈∼↓∪⍵⊃↑⊂←⊢→≥-"   // 50-5F
        + "◇ABCDEFGHIJKLMNO"    // 60-6F
        + "PQRSTUVWXYZ{⊣}$";    // 70-7E

    /// <summary>Znak widoczny w komórce ekranu; bit 7 to inwersja.</summary>
    public static char ToCharacter(byte cell) => (cell & 0x7F) - 0x20 is >= 0 and var index && index < Glyphs.Length ? Glyphs[index] : ' ';

    /// <summary>
    /// Kod, który trzeba wpisać, żeby dostać znak: symbol APL albo jego zwykły odpowiednik (<c>-</c>, <c>*</c>,
    /// <c>|</c>, <c>~</c>). Litery obu wielkości to litery APL. Znak spoza zestawu (np. Enter) przechodzi bez zmian.
    /// </summary>
    public static char ToCode(char character)
    {
        if (character is >= 'a' and <= 'z') return character;
        if (character is >= 'A' and <= 'Z') return (char)(character + ('a' - 'A'));
        character = character switch { '−' => '-', '*' => '⋆', '|' => '∣', '~' => '∼', _ => character };
        var index = Glyphs.IndexOf(character, StringComparison.Ordinal);
        return index < 0 ? character : (char)(0x20 + index);
    }
}
