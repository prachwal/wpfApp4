namespace WpfApp4.Terminal.Keyboard;

/// <summary>Keys of a VT100 keyboard that the host can send. Names are the values of the MCP `key` option.</summary>
public enum VtKey
{
    Up,
    Down,
    Right,
    Left,
    Enter,
    Backspace,
    Delete,
    Tab,
    Escape,
    Pf1,
    Pf2,
    Pf3,
    Pf4,
    Keypad0,
    Keypad1,
    Keypad2,
    Keypad3,
    Keypad4,
    Keypad5,
    Keypad6,
    Keypad7,
    Keypad8,
    Keypad9,
    KeypadMinus,
    KeypadComma,
    KeypadPeriod,
    KeypadEnter,
}

/// <summary>The terminal modes that change what a key sends.</summary>
public readonly record struct VtKeyModes(bool ApplicationCursor, bool KeypadApplication, bool NewLine, bool BackspaceSendsDelete = true);

/// <summary>
/// Turns keys into the byte sequences a VT100 sends (DEC VT100 User Guide, keyboard chapter). Allocation-free: the
/// sequences are UTF-8 literals and the output goes into a caller buffer.
/// </summary>
public static class VtKeyEncoder
{
    /// <summary>Longest sequence this encoder writes.</summary>
    public const int MaxSequenceLength = 3;

    /// <summary>Writes the sequence for <paramref name="key"/>; returns its length, or 0 if the buffer is too small.</summary>
    public static int Encode(VtKey key, VtKeyModes modes, Span<byte> destination)
    {
        ReadOnlySpan<byte> sequence = Sequence(key, modes);
        if (sequence.Length > destination.Length)
        {
            return 0;
        }

        sequence.CopyTo(destination);
        return sequence.Length;
    }

    /// <summary>
    /// Ctrl+letter and the other control keys: Ctrl+A is 0x01 ... Ctrl+Z is 0x1A, Ctrl+[ is ESC, Ctrl+? is DEL.
    /// Returns 1 when the character has a control code, otherwise 0.
    /// </summary>
    public static int EncodeControl(char ch, Span<byte> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        byte code = ch switch
        {
            >= 'a' and <= 'z' => (byte)(ch - 'a' + 1),
            >= 'A' and <= 'Z' => (byte)(ch - 'A' + 1),
            ' ' or '@' => 0x00,
            >= '[' and <= '_' => (byte)(ch - 0x40),
            '?' => 0x7F,
            _ => 0,
        };
        if (code == 0 && ch is not (' ' or '@'))
        {
            return 0;
        }

        destination[0] = code;
        return 1;
    }

    /// <summary>
    /// Typed text: ASCII passes through, '\n' becomes CR (the key Enter sends), other characters become '?'
    /// because a VT100 has no code for them. Returns the number of bytes written.
    /// </summary>
    public static int EncodeText(ReadOnlySpan<char> text, Span<byte> destination)
    {
        var count = Math.Min(text.Length, destination.Length);
        for (var i = 0; i < count; i++)
        {
            char ch = text[i];
            destination[i] = ch switch
            {
                '\n' => (byte)'\r',
                < '\u0080' => (byte)ch,
                _ => (byte)'?',
            };
        }

        return count;
    }

    private static ReadOnlySpan<byte> Sequence(VtKey key, VtKeyModes modes) => key switch
    {
        VtKey.Up => modes.ApplicationCursor ? "\u001BOA"u8 : "\u001B[A"u8,
        VtKey.Down => modes.ApplicationCursor ? "\u001BOB"u8 : "\u001B[B"u8,
        VtKey.Right => modes.ApplicationCursor ? "\u001BOC"u8 : "\u001B[C"u8,
        VtKey.Left => modes.ApplicationCursor ? "\u001BOD"u8 : "\u001B[D"u8,
        VtKey.Enter => modes.NewLine ? "\r\n"u8 : "\r"u8,
        VtKey.Backspace => modes.BackspaceSendsDelete ? "\u007F"u8 : "\b"u8,
        VtKey.Delete => "\u007F"u8,
        VtKey.Tab => "\t"u8,
        VtKey.Escape => "\u001B"u8,
        VtKey.Pf1 => "\u001BOP"u8,
        VtKey.Pf2 => "\u001BOQ"u8,
        VtKey.Pf3 => "\u001BOR"u8,
        VtKey.Pf4 => "\u001BOS"u8,
        _ => KeypadSequence(key, modes.KeypadApplication),
    };

    private static ReadOnlySpan<byte> KeypadSequence(VtKey key, bool application)
    {
        if (!application)
        {
            return key switch
            {
                VtKey.Keypad0 => "0"u8,
                VtKey.Keypad1 => "1"u8,
                VtKey.Keypad2 => "2"u8,
                VtKey.Keypad3 => "3"u8,
                VtKey.Keypad4 => "4"u8,
                VtKey.Keypad5 => "5"u8,
                VtKey.Keypad6 => "6"u8,
                VtKey.Keypad7 => "7"u8,
                VtKey.Keypad8 => "8"u8,
                VtKey.Keypad9 => "9"u8,
                VtKey.KeypadMinus => "-"u8,
                VtKey.KeypadComma => ","u8,
                VtKey.KeypadPeriod => "."u8,
                VtKey.KeypadEnter => "\r"u8,
                _ => ReadOnlySpan<byte>.Empty,
            };
        }

        return key switch
        {
            VtKey.Keypad0 => "\u001BOp"u8,
            VtKey.Keypad1 => "\u001BOq"u8,
            VtKey.Keypad2 => "\u001BOr"u8,
            VtKey.Keypad3 => "\u001BOs"u8,
            VtKey.Keypad4 => "\u001BOt"u8,
            VtKey.Keypad5 => "\u001BOu"u8,
            VtKey.Keypad6 => "\u001BOv"u8,
            VtKey.Keypad7 => "\u001BOw"u8,
            VtKey.Keypad8 => "\u001BOx"u8,
            VtKey.Keypad9 => "\u001BOy"u8,
            VtKey.KeypadMinus => "\u001BOm"u8,
            VtKey.KeypadComma => "\u001BOl"u8,
            VtKey.KeypadPeriod => "\u001BOn"u8,
            VtKey.KeypadEnter => "\u001BOM"u8,
            _ => ReadOnlySpan<byte>.Empty,
        };
    }
}
