using WpfApp4.Emu.Devices.Console;

namespace WpfApp4.Emu.Machines.Msx;

/// <summary>
/// Klawiatura MSX1: macierz 11×8 (aktywne 0). Wiersze 3–8 i cyfry wspólne dla obu układów, wiersze 0–2 zależą od układu
/// (ID BIOS-u 0x002C: 0 = JIS, inne = międzynarodowy). Kolejka i ramki ESC ] – w <see cref="MatrixKeyboard"/>.
/// Port z personal-003 <c>Msx1MachineTests.SetKeyDownMaps*</c> i <c>MsxKeyboardMatrix</c> (11×8, aktywne 0); tabele wg docs/emulation/msx1-import.md §4.
/// </summary>
public sealed class MsxKeyboard(MatrixKeyLayout layout) : MatrixKeyboard(layout, "MSX keyboard", PressCycles, ReleaseCycles)
{
    // BIOS skanuje macierz co 3. przerwanie VDP (SCNCNT; zmierzone na CF-3300: odczyty wiersza 0 co 179 208 T),
    // więc naciśnięcie i przerwa muszą trwać dłużej niż 3 ramki (150 000 T gubiło znaki, np. '*' w PRINT 6*7). 4 ramki = 238 944 T.
    public const long PressCycles = 240_000, ReleaseCycles = 240_000;

    // Tabele przed polami International/Japanese: pola statyczne inicjalizują się w kolejności tekstu.
    private static readonly (string Name, int Row, int Bit)[] SharedNamedKeys =
    [
        ("0", 0, 0), ("1", 0, 1), ("2", 0, 2), ("3", 0, 3), ("4", 0, 4), ("5", 0, 5), ("6", 0, 6), ("7", 0, 7), ("8", 1, 0), ("9", 1, 1),
        ("C", 3, 0), ("D", 3, 1), ("E", 3, 2), ("F", 3, 3), ("G", 3, 4), ("H", 3, 5), ("I", 3, 6), ("J", 3, 7),
        ("K", 4, 0), ("L", 4, 1), ("M", 4, 2), ("N", 4, 3), ("O", 4, 4), ("P", 4, 5), ("Q", 4, 6), ("R", 4, 7),
        ("S", 5, 0), ("T", 5, 1), ("U", 5, 2), ("V", 5, 3), ("W", 5, 4), ("X", 5, 5), ("Y", 5, 6), ("Z", 5, 7),
        ("A", 2, 6), ("B", 2, 7),
        ("SHIFT", 6, 0), ("CTRL", 6, 1), ("GRAPH", 6, 2), ("CAPS", 6, 3), ("CODE", 6, 4), ("F1", 6, 5), ("F2", 6, 6), ("F3", 6, 7),
        ("F4", 7, 0), ("F5", 7, 1), ("ESC", 7, 2), ("TAB", 7, 3), ("STOP", 7, 4), ("BS", 7, 5), ("SELECT", 7, 6), ("RETURN", 7, 7),
        ("SPACE", 8, 0), ("HOME", 8, 1), ("INS", 8, 2), ("DEL", 8, 3), ("LEFT", 8, 4), ("UP", 8, 5), ("DOWN", 8, 6), ("RIGHT", 8, 7),
    ];

    private static readonly (string Name, int Row, int Bit)[] InternationalNamedKeys = [.. SharedNamedKeys, ("DEAD", 2, 5)];
    private static readonly (string Name, int Row, int Bit)[] JapaneseNamedKeys = [.. SharedNamedKeys, ("_", 2, 5)];

    // Znak bez SHIFT (plain) i z SHIFT (shifted) na jednym klawiszu.
    private static readonly (char Plain, char Shifted, int Row, int Bit)[] InternationalSymbols =
    [
        ('0', ')', 0, 0), ('1', '!', 0, 1), ('2', '@', 0, 2), ('3', '#', 0, 3), ('4', '$', 0, 4), ('5', '%', 0, 5), ('6', '^', 0, 6), ('7', '&', 0, 7),
        ('8', '*', 1, 0), ('9', '(', 1, 1), ('-', '_', 1, 2), ('=', '+', 1, 3), ('\\', '|', 1, 4), ('[', '{', 1, 5), (']', '}', 1, 6), (';', ':', 1, 7),
        ('\'', '"', 2, 0), ('`', '~', 2, 1), (',', '<', 2, 2), ('.', '>', 2, 3), ('/', '?', 2, 4),
    ];

    private static readonly (char Plain, char Shifted, int Row, int Bit)[] JapaneseSymbols =
    [
        ('1', '!', 0, 1), ('2', '"', 0, 2), ('3', '#', 0, 3), ('4', '$', 0, 4), ('5', '%', 0, 5), ('6', '&', 0, 6), ('7', '\'', 0, 7),
        ('8', '(', 1, 0), ('9', ')', 1, 1), ('-', '=', 1, 2), ('^', '~', 1, 3), ('\\', '|', 1, 4), ('@', '`', 1, 5), ('[', '{', 1, 6), (';', '+', 1, 7),
        (':', '*', 2, 0), (']', '}', 2, 1), (',', '<', 2, 2), ('.', '>', 2, 3), ('/', '?', 2, 4),
        // Klawisz „_” (wiersz 2, bit 5): tablica BIOS-u CF-3300 daje bez SHIFT 0xFF (nic), z SHIFT '_' – stąd plain = shifted = '_' (wygrywa wpis z SHIFT).
        ('_', '_', 2, 5),
    ];

    private static readonly (char Char, string Key)[] ControlChars =
    [
        ('\r', "RETURN"), ('\n', "RETURN"), ('\b', "BS"), ('\u007F', "BS"), ('\t', "TAB"), (' ', "SPACE"), ('\u001B', "ESC"),
    ];

    // JIS: '0' bez SHIFT (brak pary shifted w tabeli), więc jako znak sterujący bez SHIFT.
    private static readonly (char Char, string Key)[] JapaneseControlChars = [.. ControlChars, ('0', "0")];

    /// <summary>Kod set 2 (+ prefiks E0) → klawisz dla ramek stanu z <c>PcTerminal</c>.</summary>
    private static readonly (byte Code, bool Extended, string Key)[] Set2 =
    [
        (0x5A, false, "RETURN"), (0x29, false, "SPACE"), (0x76, false, "ESC"), (0x0D, false, "TAB"), (0x66, false, "BS"),
        (0x12, false, "SHIFT"), (0x59, false, "SHIFT"), (0x14, false, "CTRL"), (0x58, false, "CAPS"), (0x11, false, "GRAPH"), (0x11, true, "CODE"),
        (0x05, false, "F1"), (0x06, false, "F2"), (0x04, false, "F3"), (0x0C, false, "F4"), (0x03, false, "F5"),
        (0x75, true, "UP"), (0x72, true, "DOWN"), (0x6B, true, "LEFT"), (0x74, true, "RIGHT"),
        (0x6C, true, "HOME"), (0x70, true, "INS"), (0x71, true, "DEL"), (0x69, true, "STOP"), (0x7A, true, "SELECT"),
        (0x1C, false, "A"), (0x32, false, "B"), (0x21, false, "C"), (0x23, false, "D"), (0x24, false, "E"), (0x2B, false, "F"),
        (0x34, false, "G"), (0x33, false, "H"), (0x43, false, "I"), (0x3B, false, "J"), (0x42, false, "K"), (0x4B, false, "L"),
        (0x3A, false, "M"), (0x31, false, "N"), (0x44, false, "O"), (0x4D, false, "P"), (0x15, false, "Q"), (0x2D, false, "R"),
        (0x1B, false, "S"), (0x2C, false, "T"), (0x3C, false, "U"), (0x2A, false, "V"), (0x1D, false, "W"), (0x22, false, "X"),
        (0x35, false, "Y"), (0x1A, false, "Z"),
        (0x16, false, "1"), (0x1E, false, "2"), (0x26, false, "3"), (0x25, false, "4"), (0x2E, false, "5"),
        (0x36, false, "6"), (0x3D, false, "7"), (0x3E, false, "8"), (0x46, false, "9"), (0x45, false, "0"),
    ];

    /// <summary>Układ międzynarodowy (C-BIOS): 11 wierszy, DEAD w wierszu 2 bit 5.</summary>
    public static MatrixKeyLayout International { get; } = new(11, InternationalNamedKeys, InternationalSymbols, Set2, ControlChars);

    /// <summary>Układ JIS (CF-3300): wiersze 0–2 wg japońskiego rozmieszczenia.</summary>
    public static MatrixKeyLayout Japanese { get; } = new(11, JapaneseNamedKeys, JapaneseSymbols, Set2, JapaneseControlChars);

    /// <summary>Układ z bajtu ID BIOS-u 0x002C (bity 0–3: 0 = Japonia).</summary>
    public static MatrixKeyLayout ForBios(ReadOnlySpan<byte> bios) => (bios[0x2C] & 0x0F) == 0 ? Japanese : International;
}
