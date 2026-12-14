namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>One press on the ZX81's 8×5 matrix; <see cref="Shift"/> also holds CAPS SHIFT
/// (row 0, column 0), which selects the legend printed above the key.</summary>
public readonly record struct Zx81KeyStroke(byte Row, byte Column, bool Shift = false);

/// <summary>One keycap of the on-screen keyboard: the physical legend printed on the key (empty for
/// SHIFT, ENTER and SPACE, which the host labels itself), the K-mode keyword the ROM inserts, and
/// the shifted legend — a symbol or a shifted keyword.</summary>
public readonly record struct Zx81Keycap(byte Row, byte Column, string Legend, string Keyword, string Shifted);

/// <summary>
/// The ZX81 keyboard as the ROM decodes it. Every entry was measured on the real ROM by pressing
/// the key and reading the edit line back through the ROM's own font (see
/// <c>Zx81KeyboardExtractionTests</c>), so it is the machine's legend, not a transcription.
///
/// <para>Like the ZX80 the ZX81 has two cursor modes: a fresh line starts in K, where a letter key
/// inserts that key's whole BASIC keyword and switches to L; in L mode letters are literal and the
/// only keywords left are the shifted ones (STOP, LPRINT, SLOW, FAST, LLIST, OR, STEP, THEN, TO).
/// Symbols stay reachable in both modes.</para>
/// </summary>
public static class Zx81KeyboardMap
{
    public const byte ShiftRow = 0;
    public const byte ShiftColumn = 0;

    /// <summary>ENTER — ends a line or runs a direct command.</summary>
    public static Zx81KeyStroke Enter { get; } = new(6, 0);

    /// <summary>K-mode keywords, measured from the ROM's own expansion.</summary>
    public static IReadOnlyDictionary<string, Zx81KeyStroke> Keywords { get; } =
        new Dictionary<string, Zx81KeyStroke>(StringComparer.Ordinal)
        {
            ["COPY"] = new(0, 1),
            ["CLEAR"] = new(0, 2),
            ["CONT"] = new(0, 3),
            ["CLS"] = new(0, 4),
            ["NEW"] = new(1, 0),
            ["SAVE"] = new(1, 1),
            ["DIM"] = new(1, 2),
            ["FOR"] = new(1, 3),
            ["GOTO"] = new(1, 4),
            ["PLOT"] = new(2, 0),
            ["UNPLOT"] = new(2, 1),
            ["REM"] = new(2, 2),
            ["RUN"] = new(2, 3),
            ["RAND"] = new(2, 4),
            ["PRINT"] = new(5, 0),
            ["POKE"] = new(5, 1),
            ["INPUT"] = new(5, 2),
            ["IF"] = new(5, 3),
            ["RETURN"] = new(5, 4),
            ["LET"] = new(6, 1),
            ["LIST"] = new(6, 2),
            ["LOAD"] = new(6, 3),
            ["GOSUB"] = new(6, 4),
            ["PAUSE"] = new(7, 2),
            ["NEXT"] = new(7, 3),
            ["SCROLL"] = new(7, 4),
        };

    /// <summary>Shifted keywords: reachable once the cursor has left K mode.</summary>
    public static IReadOnlyDictionary<string, Zx81KeyStroke> ShiftedKeywords { get; } =
        new Dictionary<string, Zx81KeyStroke>(StringComparer.Ordinal)
        {
            ["STOP"] = new(1, 0, Shift: true),
            ["LPRINT"] = new(1, 1, Shift: true),
            ["SLOW"] = new(1, 2, Shift: true),
            ["FAST"] = new(1, 3, Shift: true),
            ["LLIST"] = new(1, 4, Shift: true),
            ["OR"] = new(2, 1, Shift: true),
            ["STEP"] = new(2, 2, Shift: true),
            ["AND"] = new(3, 1, Shift: true),
            ["THEN"] = new(3, 2, Shift: true),
            ["TO"] = new(3, 3, Shift: true),
        };

    /// <summary>Literal characters: letters (L mode), digits, space, and the shifted symbols.</summary>
    public static IReadOnlyDictionary<char, Zx81KeyStroke> Characters { get; } =
        new Dictionary<char, Zx81KeyStroke>
        {
            ['A'] = new(1, 0),
            ['B'] = new(7, 4),
            ['C'] = new(0, 3),
            ['D'] = new(1, 2),
            ['E'] = new(2, 2),
            ['F'] = new(1, 3),
            ['G'] = new(1, 4),
            ['H'] = new(6, 4),
            ['I'] = new(5, 2),
            ['J'] = new(6, 3),
            ['K'] = new(6, 2),
            ['L'] = new(6, 1),
            ['M'] = new(7, 2),
            ['N'] = new(7, 3),
            ['O'] = new(5, 1),
            ['P'] = new(5, 0),
            ['Q'] = new(2, 0),
            ['R'] = new(2, 3),
            ['S'] = new(1, 1),
            ['T'] = new(2, 4),
            ['U'] = new(5, 3),
            ['V'] = new(0, 4),
            ['W'] = new(2, 1),
            ['X'] = new(0, 2),
            ['Y'] = new(5, 4),
            ['Z'] = new(0, 1),
            ['0'] = new(4, 0),
            ['1'] = new(3, 0),
            ['2'] = new(3, 1),
            ['3'] = new(3, 2),
            ['4'] = new(3, 3),
            ['5'] = new(3, 4),
            ['6'] = new(4, 4),
            ['7'] = new(4, 3),
            ['8'] = new(4, 2),
            ['9'] = new(4, 1),
            [' '] = new(7, 0),
            ['.'] = new(7, 1),
            [':'] = new(0, 1, Shift: true),
            [';'] = new(0, 2, Shift: true),
            ['?'] = new(0, 3, Shift: true),
            ['/'] = new(0, 4, Shift: true),
            ['"'] = new(5, 0, Shift: true),
            [')'] = new(5, 1, Shift: true),
            ['('] = new(5, 2, Shift: true),
            ['='] = new(6, 1, Shift: true),
            ['+'] = new(6, 2, Shift: true),
            ['-'] = new(6, 3, Shift: true),
            ['£'] = new(7, 0, Shift: true),
            [','] = new(7, 1, Shift: true),
            ['>'] = new(7, 2, Shift: true),
            ['<'] = new(7, 3, Shift: true),
            ['*'] = new(7, 4, Shift: true),
        };

    /// <summary>Two-character symbols the shifted keys produce: they win over their single-character
    /// prefixes when matched.</summary>
    public static IReadOnlyDictionary<string, Zx81KeyStroke> Symbols { get; } =
        new Dictionary<string, Zx81KeyStroke>(StringComparer.Ordinal)
        {
            ["**"] = new(6, 4, Shift: true),
            ["<="] = new(2, 3, Shift: true),
            ["<>"] = new(2, 4, Shift: true),
            [">="] = new(5, 4, Shift: true),
        };

    private static readonly string[] LongestFirst = BuildOrder();

    /// <summary>The 40 matrix keys as keycaps, in physical row order, derived from the tables above
    /// rather than transcribed — an on-screen keyboard therefore cannot drift from the ROM's legend.</summary>
    public static IReadOnlyList<Zx81Keycap> ToKeycaps()
    {
        var legends = new Dictionary<(byte Row, byte Column), string>();
        var keywords = new Dictionary<(byte Row, byte Column), string>();
        var shifted = new Dictionary<(byte Row, byte Column), string>();

        foreach ((char character, Zx81KeyStroke stroke) in Characters)
        {
            var position = (stroke.Row, stroke.Column);
            if (stroke.Shift)
            {
                shifted[position] = character.ToString();
            }
            else
            {
                legends[position] = character.ToString();
            }
        }

        foreach ((string word, Zx81KeyStroke stroke) in Keywords)
        {
            keywords[(stroke.Row, stroke.Column)] = word;
        }

        foreach ((string word, Zx81KeyStroke stroke) in ShiftedKeywords)
        {
            shifted[(stroke.Row, stroke.Column)] = word;
        }

        // Two-character symbols ("**", "<=", "<>", ">=") beat their single-character siblings.
        foreach ((string symbol, Zx81KeyStroke stroke) in Symbols)
        {
            shifted[(stroke.Row, stroke.Column)] = symbol;
        }

        var keycaps = new List<Zx81Keycap>(40);
        for (int row = 0; row < 8; row++)
        {
            for (int column = 0; column < 5; column++)
            {
                var position = ((byte)row, (byte)column);
                keycaps.Add(new Zx81Keycap(
                    (byte)row,
                    (byte)column,
                    legends.TryGetValue(position, out string? legend) ? legend : string.Empty,
                    keywords.TryGetValue(position, out string? keyword) ? keyword : string.Empty,
                    shifted.TryGetValue(position, out string? shiftLegend) ? shiftLegend : string.Empty));
            }
        }

        return keycaps;
    }

    /// <summary>
    /// Turns text into the key presses that produce it, honouring the K/L cursor modes and the
    /// ZX81's limits. Returns false, without a partial plan, when the text cannot be typed.
    /// </summary>
    public static bool TryPlan(string text, out List<Zx81KeyStroke> strokes)
    {
        ArgumentNullException.ThrowIfNull(text);
        strokes = new List<Zx81KeyStroke>(text.Length);
        bool keywordMode = true;
        int index = 0;

        while (index < text.Length)
        {
            char current = text[index];
            if (current is '\n' or '\r')
            {
                strokes.Add(Enter);
                keywordMode = true;
                index++;
                // A CR LF pair is one line end.
                if (current == '\r' && index < text.Length && text[index] == '\n')
                {
                    index++;
                }

                continue;
            }

            if (TryMatchMultiCharacter(text, index, keywordMode, out Zx81KeyStroke multiStroke, out int consumed))
            {
                strokes.Add(multiStroke);
                keywordMode = false;
                index += consumed;
                continue;
            }

            char wanted = char.ToUpperInvariant(current);
            if (keywordMode && char.IsLetter(wanted))
            {
                strokes.Clear();
                return false;
            }

            if (!Characters.TryGetValue(wanted, out Zx81KeyStroke characterStroke))
            {
                strokes.Clear();
                return false;
            }

            strokes.Add(characterStroke);
            index++;
        }

        return true;
    }

    private static bool TryMatchMultiCharacter(string text, int index, bool keywordMode, out Zx81KeyStroke stroke, out int consumed)
    {
        foreach (string candidate in LongestFirst)
        {
            if (candidate.Length < 2 || text.Length - index < candidate.Length)
            {
                continue;
            }

            Zx81KeyStroke? found = null;
            if (keywordMode && Keywords.TryGetValue(candidate, out Zx81KeyStroke keyword))
            {
                found = keyword;
            }
            else if (!keywordMode && ShiftedKeywords.TryGetValue(candidate, out Zx81KeyStroke shifted))
            {
                found = shifted;
            }
            else if (Symbols.TryGetValue(candidate, out Zx81KeyStroke symbol))
            {
                found = symbol;
            }

            if (found is not null &&
                string.Compare(text, index, candidate, 0, candidate.Length, StringComparison.OrdinalIgnoreCase) == 0)
            {
                stroke = found.Value;
                consumed = candidate.Length;
                return true;
            }
        }

        stroke = default;
        consumed = 0;
        return false;
    }

    private static string[] BuildOrder()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (string keyword in Keywords.Keys)
        {
            all.Add(keyword);
        }

        foreach (string keyword in ShiftedKeywords.Keys)
        {
            all.Add(keyword);
        }

        foreach (string symbol in Symbols.Keys)
        {
            all.Add(symbol);
        }

        return [.. all.OrderByDescending(c => c.Length).ThenBy(c => c, StringComparer.Ordinal)];
    }
}
