using WpfApp4.Emu.Devices.Console;

namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>
/// Klawiatura CPC: macierz 10×8 (wiersz = wybór w PPI, bit = kolumna odczytu; aktywne 0) plus joystick w wierszu 9 (bity 0–5).
/// Pozycje wg CPC Wiki i firmware z personal-004 (<c>Cpc464BootTests.KeyFor</c>: P, R, I, N, T, spacja, 1, 2, SHIFT).
/// Kolejka konsoli (naciśnięcie 160 000 T, przerwa 240 000 T), ESC [ i ramki ESC ] – w <see cref="MatrixKeyboard"/>; tu tylko tabele i joystick.
/// </summary>
public sealed class CpcKeyboard() : MatrixKeyboard(CpcLayout, "CPC keyboard", PressCycles, ReleaseCycles)
{
    public const long PressCycles = 160_000, ReleaseCycles = 240_000;
    private const int JoystickRow = 9;
    private const int Joystick2Row = 6;

    private static readonly (string Name, int Row, int Bit)[] NamedKeys =
    [
        ("UP", 0, 0), ("RIGHT", 0, 1), ("DOWN", 0, 2), ("F9", 0, 3), ("F6", 0, 4), ("F3", 0, 5), ("ENTER", 0, 6), ("F.", 0, 7),
        ("LEFT", 1, 0), ("COPY", 1, 1), ("F7", 1, 2), ("F8", 1, 3), ("F5", 1, 4), ("F1", 1, 5), ("F2", 1, 6), ("F0", 1, 7),
        ("CLR", 2, 0), ("RETURN", 2, 2), ("F4", 2, 4), ("SHIFT", 2, 5), ("CONTROL", 2, 7),
        ("SPACE", 5, 7), ("ESC", 8, 2), ("TAB", 8, 4), ("CAPS", 8, 6), ("DEL", 9, 7),
        ("A", 8, 5), ("B", 6, 6), ("C", 7, 6), ("D", 7, 5), ("E", 7, 2), ("F", 6, 5), ("G", 6, 4), ("H", 5, 4), ("I", 4, 3),
        ("J", 5, 5), ("K", 4, 5), ("L", 4, 4), ("M", 4, 6), ("N", 5, 6), ("O", 4, 2), ("P", 3, 3), ("Q", 8, 3), ("R", 6, 2),
        ("S", 7, 4), ("T", 6, 3), ("U", 5, 2), ("V", 6, 7), ("W", 7, 3), ("X", 7, 7), ("Y", 5, 3), ("Z", 8, 7),
    ];

    // Znak bez SHIFT (plain) i z SHIFT (shifted) na jednym klawiszu.
    private static readonly (char Plain, char Shifted, int Row, int Bit)[] Symbols =
    [
        ('0', '_', 4, 0), ('9', ')', 4, 1), ('8', '(', 5, 0), ('7', '\'', 5, 1), ('6', '&', 6, 0), ('5', '%', 6, 1),
        ('4', '$', 7, 0), ('3', '#', 7, 1), ('1', '!', 8, 0), ('2', '"', 8, 1),
        ('[', '{', 2, 1), (']', '}', 2, 3), ('\\', '`', 2, 6), ('^', '£', 3, 0), ('-', '=', 3, 1), ('@', '|', 3, 2),
        (';', '+', 3, 4), (':', '*', 3, 5), ('/', '?', 3, 6), ('.', '>', 3, 7), (',', '<', 4, 7),
    ];

    /// <summary>Kod set 2 (+ prefiks E0) → klawisz CPC dla ramek stanu.</summary>
    private static readonly (byte Code, bool Extended, string Key)[] Set2 =
    [
        (0x75, true, "UP"), (0x72, true, "DOWN"), (0x6B, true, "LEFT"), (0x74, true, "RIGHT"),
        (0x71, true, "CLR"), (0x69, true, "COPY"),
        (0x29, false, "SPACE"), (0x5A, false, "RETURN"), (0x5A, true, "ENTER"), (0x76, false, "ESC"), (0x0D, false, "TAB"),
        (0x66, false, "DEL"), (0x12, false, "SHIFT"), (0x59, false, "SHIFT"), (0x14, false, "CONTROL"), (0x58, false, "CAPS"),
        (0x03, false, "F5"), (0x0B, false, "F6"), (0x83, false, "F7"), (0x0A, false, "F8"), (0x01, false, "F9"), (0x09, false, "F0"),
        (0x1C, false, "A"), (0x32, false, "B"), (0x21, false, "C"), (0x23, false, "D"), (0x24, false, "E"), (0x2B, false, "F"),
        (0x34, false, "G"), (0x33, false, "H"), (0x43, false, "I"), (0x3B, false, "J"), (0x42, false, "K"), (0x4B, false, "L"),
        (0x3A, false, "M"), (0x31, false, "N"), (0x44, false, "O"), (0x4D, false, "P"), (0x15, false, "Q"), (0x2D, false, "R"),
        (0x1B, false, "S"), (0x2C, false, "T"), (0x3C, false, "U"), (0x2A, false, "V"), (0x1D, false, "W"), (0x22, false, "X"),
        (0x35, false, "Y"), (0x1A, false, "Z"),
        (0x16, false, "1"), (0x1E, false, "2"), (0x26, false, "3"), (0x25, false, "4"), (0x2E, false, "5"),
        (0x36, false, "6"), (0x3D, false, "7"), (0x3E, false, "8"), (0x46, false, "9"), (0x45, false, "0"),
    ];

    private static readonly (char Char, string Key)[] Control =
    [
        ('\r', "RETURN"), ('\n', "RETURN"), ('\t', "TAB"), ('\b', "DEL"), ('\u007F', "DEL"), (' ', "SPACE"), ('\u001B', "ESC"),
    ];

    /// <summary>Układ CPC (10 wierszy). Deklarowany po tabelach – pola statyczne inicjalizują się w kolejności tekstu.</summary>
    public static MatrixKeyLayout CpcLayout { get; } = new(10, NamedKeys, Symbols, Set2, Control);

    /// <summary>Pozycje klawiszy po nazwie (klawisze nazwane, litery, każdy znak z tabeli – obie strony klawisza).</summary>
    public static IReadOnlyDictionary<string, (int Row, int Bit)> Positions => CpcLayout.Positions;

    /// <summary>Mapuje znak ASCII na pozycję klawisza; <paramref name="shift"/> = trzeba przytrzymać SHIFT.</summary>
    public static bool TryMap(char c, out (int Row, int Bit) key, out bool shift) => CpcLayout.TryMap(c, out key, out shift);

    private byte _joystick;
    private byte _joystick2;

    /// <summary>Joystick 1: bity 0–5 = ↑ ↓ ← → fire 2 fire 1 (1 = wciśnięty), wiersz 9 macierzy.</summary>
    public void SetJoystick(byte bits) => Volatile.Write(ref _joystick, (byte)(bits & 0x3F));

    /// <summary>Joystick 2 (rozdzielacz Y): bity 0–5 = ↑ ↓ ← → fire 2 fire 1 (1 = wciśnięty), wiersz 6 macierzy.</summary>
    public void SetJoystick2(byte bits) => Volatile.Write(ref _joystick2, (byte)(bits & 0x3F));

    protected override byte ExtraPressedBits(int row) => row switch
    {
        JoystickRow => Volatile.Read(ref _joystick),
        Joystick2Row => Volatile.Read(ref _joystick2),
        _ => 0,
    };
}
