namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>
/// Host characters and modifiers to Apple Lisa keyboard event bytes (Hardware Manual Sep 1982, Keyboard Matrix).
/// An event byte from the keyboard COPS carries the state in bit 7 (1 = key down, 0 = key up) and the key code in bits 6-0.
/// </summary>
public static class LisaKeyboard
{
    public const byte KeyDown = 0x80;
    public const byte KeyShift = 0x7E;
    public const byte KeyCapsLock = 0x57;
    public const byte KeyOption = 0x7A;
    public const byte KeyCommand = 0x79;

    /// <summary>Maps one host character to a key-down event byte; unsupported characters return false.</summary>
    public static bool TryMap(char character, out byte code)
    {
        byte raw = character switch
        {
            '`' or '~' => 0x40,
            '1' or '!' => 0x44,
            '2' or '@' => 0x45,
            '3' or '#' => 0x46,
            '4' or '$' => 0x47,
            '5' or '%' => 0x48,
            '6' or '^' => 0x49,
            '7' or '&' => 0x4A,
            '8' or '*' => 0x4B,
            '9' or '(' => 0x4C,
            '0' or ')' => 0x4D,
            '-' or '_' => 0x4E,
            '=' or '+' => 0x5F,
            '\b' => 0x4F,
            '\t' => 0x5E,
            'Q' or 'q' => 0x50,
            'W' or 'w' => 0x51,
            'E' or 'e' => 0x52,
            'R' or 'r' => 0x53,
            'T' or 't' => 0x41,
            'Y' or 'y' => 0x42,
            'U' or 'u' => 0x5A,
            'I' or 'i' => 0x5B,
            'O' or 'o' => 0x5C,
            'P' or 'p' => 0x5D,
            '[' or '{' => 0x54,
            ']' or '}' => 0x55,
            '\\' or '|' => 0x77,
            'A' or 'a' => 0x70,
            'S' or 's' => 0x71,
            'D' or 'd' => 0x72,
            'F' or 'f' => 0x73,
            'G' or 'g' => 0x61,
            'H' or 'h' => 0x62,
            'J' or 'j' => 0x63,
            'K' or 'k' => 0x65,
            'L' or 'l' => 0x66,
            ';' or ':' => 0x64,
            '\'' or '"' => 0x74,
            '\r' or '\n' => 0x76,
            'Z' or 'z' => 0x60,
            'X' or 'x' => 0x67,
            'C' or 'c' => 0x68,
            'V' or 'v' => 0x69,
            'B' or 'b' => 0x6A,
            'N' or 'n' => 0x6B,
            'M' or 'm' => 0x6C,
            ',' or '<' => 0x6D,
            '.' or '>' => 0x6E,
            '/' or '?' => 0x75,
            ' ' => 0x6F,
            '\u001B' => 0x20,
            '\u2190' => 0x2B,
            '\u2192' => 0x2C,
            '\u2191' => 0x2D,
            '\u2193' => 0x2E,
            _ => 0
        };

        if (raw == 0) { code = 0; return false; }
        code = (byte)(KeyDown | raw);
        return true;
    }

    public static bool NeedsShift(char character) => character is
        '~' or '!' or '@' or '#' or '$' or '%' or '^' or '&' or '*' or '(' or ')' or '_' or '+' or
        '{' or '}' or '|' or ':' or '"' or '<' or '>' or '?' or (>= 'A' and <= 'Z');

    /// <summary>The key-down event byte of one matrix position.</summary>
    public static byte Event(int row, int column) => (byte)(KeyDown | ((row & 0x07) << 4) | (column & 0x0F));

    /// <summary>The release byte of an event byte (bit 7 clear).</summary>
    public static byte Release(byte code) => (byte)(code & 0x7F);
}
