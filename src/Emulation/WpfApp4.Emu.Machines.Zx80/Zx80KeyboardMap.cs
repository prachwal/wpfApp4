namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>One press on the ZX80's 8×5 matrix; <see cref="Shift"/> also holds CAPS SHIFT
/// (row 0, column 0), which selects the symbol printed above the key.</summary>
public readonly record struct Zx80KeyStroke(byte Row, byte Column, bool Shift = false);

/// <summary>One keycap of the on-screen keyboard: the physical legend printed on the key (empty for
/// SHIFT, ENTER and SPACE, which the host labels itself), the K-mode keyword the ROM inserts, and
/// the shifted legend — a symbol or a shifted keyword.</summary>
public readonly record struct Zx80Keycap(byte Row, byte Column, string Legend, string Keyword, string Shifted);

/// <summary>
/// The ZX80 keyboard as the ROM actually decodes it. Every entry was measured on the real ROM
/// (each key pressed and the screen glyphs decoded through the ROM's own font — see
/// <c>Zx80KeyboardExtractionTests</c>), which is why the keyword list looks unusual: the ROM
/// assigns PRINT to the O key, LIST to A, and so on, and four keys have no keyword at all.
///
/// <para>The ZX80 is a two-mode keyboard: a fresh line starts in K mode, where a letter key
/// inserts that key's whole BASIC keyword and switches to L; in L mode the letter keys produce
/// literal letters, and the only keywords still reachable are the shifted ones (NOT, AND, THEN,
/// TO, OR). <see cref="TryPlan"/> models exactly that.</para>
/// </summary>
public static class Zx80KeyboardMap
{
    /// <summary>CAPS SHIFT: row 0, column 0 on the matrix.</summary>
    public const byte ShiftRow = 0;
    public const byte ShiftColumn = 0;

    /// <summary>ENTER — ends a line or runs a direct command.</summary>
    public static Zx80KeyStroke Enter { get; } = new(6, 0);

    /// <summary>K-mode keywords: the word the ROM displays when that key is pressed on a fresh
    /// line. Measured from the ROM's own keyword expansion.</summary>
    public static IReadOnlyDictionary<string, Zx80KeyStroke> Keywords { get; } =
        new Dictionary<string, Zx80KeyStroke>(StringComparer.Ordinal)
        {
            ["CLEAR"] = new(0, 2),
            ["CLS"] = new(0, 3),
            ["GOSUB"] = new(0, 4),
            ["GO SUB"] = new(0, 4),
            ["LIST"] = new(1, 0),
            ["STOP"] = new(1, 1),
            ["DIM"] = new(1, 2),
            ["FOR"] = new(1, 3),
            ["GOTO"] = new(1, 4),
            ["GO TO"] = new(1, 4),
            ["NEW"] = new(2, 0),
            ["LOAD"] = new(2, 1),
            ["SAVE"] = new(2, 2),
            ["RUN"] = new(2, 3),
            ["CONTINUE"] = new(2, 4),
            ["PRINT"] = new(5, 1),
            ["INPUT"] = new(5, 2),
            ["IF"] = new(5, 3),
            ["REM"] = new(5, 4),
            ["LET"] = new(6, 2),
            ["RANDOMISE"] = new(6, 3),
            ["POKE"] = new(6, 4),
            ["NEXT"] = new(7, 3),
            ["RETURN"] = new(7, 4),
        };

    /// <summary>Keywords reachable once the cursor has left K mode — the shifted digit keys.</summary>
    public static IReadOnlyDictionary<string, Zx80KeyStroke> ShiftedKeywords { get; } =
        new Dictionary<string, Zx80KeyStroke>(StringComparer.Ordinal)
        {
            ["NOT"] = new(3, 0, Shift: true),
            ["AND"] = new(3, 1, Shift: true),
            ["THEN"] = new(3, 2, Shift: true),
            ["TO"] = new(3, 3, Shift: true),
            ["OR"] = new(7, 4, Shift: true),
        };

    /// <summary>Literal characters: letters (L mode), digits, space, and the shifted symbols.</summary>
    public static IReadOnlyDictionary<char, Zx80KeyStroke> Characters { get; } =
        new Dictionary<char, Zx80KeyStroke>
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
            ['"'] = new(5, 4, Shift: true),
            ['('] = new(5, 2, Shift: true),
            [')'] = new(5, 1, Shift: true),
            ['*'] = new(5, 0, Shift: true),
            ['+'] = new(6, 2, Shift: true),
            ['-'] = new(6, 3, Shift: true),
            ['='] = new(6, 1, Shift: true),
            ['<'] = new(7, 3, Shift: true),
            [';'] = new(0, 2, Shift: true),
            [','] = new(7, 1, Shift: true),
            ['/'] = new(0, 4, Shift: true),
        };

    private static string[] LongestKeywordsFirst =
        [.. Keywords.Keys.Concat(ShiftedKeywords.Keys)
            .OrderByDescending(k => k.Length).ThenBy(k => k, StringComparer.Ordinal)];

    /// <summary>The 40 matrix keys as keycaps, in physical row order, derived from the tables above
    /// rather than transcribed — an on-screen keyboard therefore cannot drift from the ROM's legend.</summary>
    public static IReadOnlyList<Zx80Keycap> ToKeycaps()
    {
        var legends = new Dictionary<(byte Row, byte Column), string>();
        var keywords = new Dictionary<(byte Row, byte Column), string>();
        var shifted = new Dictionary<(byte Row, byte Column), string>();

        foreach ((char character, Zx80KeyStroke stroke) in Characters)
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

        foreach ((string word, Zx80KeyStroke stroke) in Keywords)
        {
            var position = (stroke.Row, stroke.Column);
            // "GOSUB" and "GO SUB" share a key: the longer spelling is the one the ROM displays.
            if (!keywords.TryGetValue(position, out string? existing) || word.Length > existing.Length)
            {
                keywords[position] = word;
            }
        }

        foreach ((string word, Zx80KeyStroke stroke) in ShiftedKeywords)
        {
            shifted[(stroke.Row, stroke.Column)] = word;
        }

        var keycaps = new List<Zx80Keycap>(40);
        for (int row = 0; row < 8; row++)
        {
            for (int column = 0; column < 5; column++)
            {
                var position = ((byte)row, (byte)column);
                keycaps.Add(new Zx80Keycap(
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
    /// ZX80's limits (a keyword is only available at the start of a line, or shifted once the
    /// cursor has left K). Returns false, without a partial plan, when the text cannot be typed.
    /// </summary>
    public static bool TryPlan(string text, out List<Zx80KeyStroke> strokes)
    {
        ArgumentNullException.ThrowIfNull(text);
        strokes = new List<Zx80KeyStroke>(text.Length);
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

            if (TryMatchKeyword(text, index, keywordMode, out Zx80KeyStroke keywordStroke, out int consumed))
            {
                strokes.Add(keywordStroke);
                keywordMode = false;
                index += consumed;
                continue;
            }

            char wanted = char.ToUpperInvariant(current);
            if (wanted != current && !char.IsLetter(wanted))
            {
                strokes.Clear();
                return false;
            }

            if (keywordMode && char.IsLetter(wanted))
            {
                // In K mode every letter key stands for its keyword, so a literal letter here
                // would insert the wrong text.
                strokes.Clear();
                return false;
            }

            if (!Characters.TryGetValue(wanted, out Zx80KeyStroke characterStroke))
            {
                strokes.Clear();
                return false;
            }

            strokes.Add(characterStroke);
            index++;
        }

        return true;
    }

    private static bool TryMatchKeyword(string text, int index, bool keywordMode, out Zx80KeyStroke stroke, out int consumed)
    {
        IReadOnlyDictionary<string, Zx80KeyStroke> table = keywordMode ? Keywords : ShiftedKeywords;
        foreach (string keyword in LongestKeywordsFirst)
        {
            if (!table.ContainsKey(keyword) || text.Length - index < keyword.Length)
            {
                continue;
            }

            if (string.Compare(text, index, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) == 0)
            {
                stroke = table[keyword];
                consumed = keyword.Length;
                return true;
            }
        }

        stroke = default;
        consumed = 0;
        return false;
    }
}
