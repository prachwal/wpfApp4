namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>
/// Host characters to Apple Lisa keyboard event bytes. An event byte from the keyboard COPS carries the state in bit 7
/// (1 = key down) and the matrix position in bits 6-4 (row) and 3-0 (column within the row); the special values the
/// documentation lists ($FB-$FF) are keyboard-side status reports, not keys.
/// The positions below are <b>provisional</b>: the September 1982 manual figure that maps matrix rows to keys is not
/// in this repository and the boot ROM builds its own translation table in RAM ($053A) from a source that has not been
/// identified, so no verified row/column assignment could be derived from the sources available here. They are laid out
/// in reading order (digits, letters, then the control keys) and exist so <c>send_text</c> has a stable, documented
/// mapping; replacing them once the matrix figure is verified changes only this table.
/// </summary>
public static class LisaKeyboard
{
    public const byte KeyDown = 0x80;
    private const byte DigitsRow = 0x00;
    private const byte LettersFirstRow = 0x01;
    private const byte LettersSecondRow = 0x02;
    private const byte ControlRow = 0x03;

    /// <summary>Maps one host character to a key-down event byte; unsupported characters return false.</summary>
    public static bool TryMap(char character, out byte code)
    {
        switch (character)
        {
            case >= '0' and <= '9': code = Event(DigitsRow, character - '0'); return true;
            case >= 'a' and <= 'z': return TryMap(char.ToUpperInvariant(character), out code);
            case >= 'A' and <= 'P': code = Event(LettersFirstRow, character - 'A'); return true;
            case >= 'Q' and <= 'Z': code = Event(LettersSecondRow, character - 'Q'); return true;
            case '\r' or '\n': code = Event(ControlRow, 0); return true;
            case '\u001B': code = Event(ControlRow, 1); return true;
            case ' ': code = Event(ControlRow, 2); return true;
            case '\b': code = Event(ControlRow, 3); return true;
            case '\u2190': code = Event(ControlRow, 4); return true;
            case '\u2192': code = Event(ControlRow, 5); return true;
            case '\u2191': code = Event(ControlRow, 6); return true;
            case '\u2193': code = Event(ControlRow, 7); return true;
            default: code = 0; return false;
        }
    }

    /// <summary>The key-down event byte of one matrix position.</summary>
    public static byte Event(int row, int column) => (byte)(KeyDown | ((row & 0x07) << 4) | (column & 0x0F));

    /// <summary>The release byte of an event byte (bit 7 clear).</summary>
    public static byte Release(byte code) => (byte)(code & 0x7F);
}
