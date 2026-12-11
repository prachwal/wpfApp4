namespace WpfApp4.Emu.Devices.Console;

/// <summary>
/// Układ klawiatury macierzowej: klawisze nazwane, znaki (bez/z SHIFT), kody set 2 (+E0) dla ramek ESC ], znaki sterujące konsoli.
/// Wymagane nazwy w <see cref="Positions"/>: SHIFT, ESC, UP, DOWN, LEFT, RIGHT (używa ich <see cref="MatrixKeyboard"/>).
/// Wyjęte z <c>CpcKeyboard</c> (tabele CPC zostały w nim).
/// </summary>
public sealed class MatrixKeyLayout
{
    private readonly Dictionary<char, (int Row, int Bit, bool Shift)> _charMap;
    private readonly Dictionary<(byte Code, bool Extended), (int Row, int Bit)> _set2Map;

    /// <param name="controlChars">Znak konsoli → nazwa klawisza (np. '\r' → RETURN), bez SHIFT.</param>
    /// <param name="lowercaseLettersUnshifted">true: a = bez SHIFT, A = z SHIFT; false: obie wielkości bez SHIFT.</param>
    public MatrixKeyLayout(int rows,
        IReadOnlyList<(string Name, int Row, int Bit)> namedKeys,
        IReadOnlyList<(char Plain, char Shifted, int Row, int Bit)> symbols,
        IReadOnlyList<(byte Code, bool Extended, string Key)> set2,
        IReadOnlyList<(char Char, string Key)> controlChars,
        bool lowercaseLettersUnshifted = true)
    {
        Rows = rows;

        var positions = new Dictionary<string, (int Row, int Bit)>(StringComparer.Ordinal);
        foreach (var (name, row, bit) in namedKeys) positions[name] = (row, bit);
        foreach (var (plain, shifted, row, bit) in symbols)
        {
            positions[plain.ToString()] = (row, bit);
            positions[shifted.ToString()] = (row, bit);
        }
        foreach (var required in (string[])["SHIFT", "ESC", "UP", "DOWN", "LEFT", "RIGHT"])
            if (!positions.ContainsKey(required)) throw new ArgumentException($"Brak klawisza {required} w układzie.", nameof(namedKeys));
        Positions = positions;

        _charMap = [];
        foreach (var (c, key) in controlChars)
        {
            var (row, bit) = positions[key];
            _charMap[c] = (row, bit, false);
        }
        foreach (var (name, row, bit) in namedKeys)
        {
            if (name.Length != 1 || !char.IsAsciiLetterUpper(name[0])) continue;
            _charMap[char.ToLowerInvariant(name[0])] = (row, bit, false);
            _charMap[name[0]] = (row, bit, lowercaseLettersUnshifted);
        }
        foreach (var (plain, shifted, row, bit) in symbols)
        {
            _charMap[plain] = (row, bit, false);
            _charMap[shifted] = (row, bit, true);
        }

        _set2Map = set2.ToDictionary(entry => (entry.Code, entry.Extended), entry => positions[entry.Key]);
    }

    public int Rows { get; }

    /// <summary>Pozycje klawiszy po nazwie (klawisze nazwane, litery, każdy znak z tabeli – obie strony klawisza).</summary>
    public IReadOnlyDictionary<string, (int Row, int Bit)> Positions { get; }

    /// <summary>Mapuje znak ASCII na pozycję klawisza; <paramref name="shift"/> = trzeba przytrzymać SHIFT.</summary>
    public bool TryMap(char c, out (int Row, int Bit) key, out bool shift)
    {
        if (_charMap.TryGetValue(c, out var entry))
        {
            key = (entry.Row, entry.Bit);
            shift = entry.Shift;
            return true;
        }

        key = default;
        shift = false;
        return false;
    }

    /// <summary>Kod set 2 (+ prefiks E0) → klawisz macierzy dla ramek stanu.</summary>
    public bool TryMapSet2(byte code, bool extended, out (int Row, int Bit) key) => _set2Map.TryGetValue((code, extended), out key);
}
