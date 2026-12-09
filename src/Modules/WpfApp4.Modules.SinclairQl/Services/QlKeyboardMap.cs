using System.Numerics;
using System.Windows.Input;

namespace WpfApp4.Modules.SinclairQl.Services;

public readonly record struct QlKeyPosition(int Row, byte Bit);

/// <summary>Physical host key positions in the Sinclair QL 8x8 KEYROW matrix.</summary>
public static class QlKeyboardMap
{
    public static bool TryMap(Key key, out QlKeyPosition position)
    {
        (int row, int bit) = key switch
        {
            Key.LeftShift or Key.RightShift => (7, 0x01), Key.LeftCtrl or Key.RightCtrl => (7, 0x02),
            Key.LeftAlt or Key.RightAlt => (7, 0x04),
            Key.A => (4, 0x10), Key.B => (2, 0x10), Key.C => (2, 0x08), Key.D => (4, 0x40), Key.E => (6, 0x10),
            Key.F => (3, 0x10), Key.G => (3, 0x40), Key.H => (4, 0x04), Key.I => (5, 0x04), Key.J => (4, 0x80),
            Key.K => (3, 0x04), Key.L => (4, 0x01), Key.M => (2, 0x40), Key.N => (7, 0x40), Key.O => (5, 0x80),
            Key.P => (4, 0x20), Key.Q => (6, 0x08), Key.R => (5, 0x10), Key.S => (3, 0x08), Key.T => (6, 0x40),
            Key.U => (6, 0x80), Key.V => (7, 0x10), Key.W => (5, 0x02), Key.X => (7, 0x08), Key.Y => (5, 0x40), Key.Z => (2, 0x02),
            Key.D0 => (6, 0x20), Key.D1 => (4, 0x08), Key.D2 => (6, 0x02), Key.D3 => (4, 0x02), Key.D4 => (0, 0x40),
            Key.D5 => (0, 0x04), Key.D6 => (6, 0x04), Key.D7 => (0, 0x80), Key.D8 => (6, 0x01), Key.D9 => (5, 0x01),
            Key.CapsLock => (3, 0x02), Key.Tab => (5, 0x08), Key.Enter => (1, 0x01), Key.Left => (1, 0x02),
            Key.Up => (1, 0x04), Key.Escape => (1, 0x08), Key.Right => (1, 0x10), Key.Space => (1, 0x40), Key.Down => (1, 0x80),
            Key.F4 => (0, 0x01), Key.F1 => (0, 0x02), Key.F2 => (0, 0x08), Key.F3 => (0, 0x10), Key.F5 => (0, 0x20),
            Key.OemOpenBrackets => (3, 0x01), Key.OemCloseBrackets => (2, 0x01), Key.OemMinus => (5, 0x20),
            Key.OemPlus => (3, 0x20), Key.OemPipe => (1, 0x20), Key.OemSemicolon => (3, 0x80),
            Key.OemQuotes => (2, 0x80), Key.OemComma => (7, 0x80), Key.OemPeriod => (2, 0x04),
            Key.OemQuestion => (7, 0x20), Key.Oem102 => (7, 0x80), Key.OemTilde => (2, 0x20),
            _ => (-1, 0)
        };
        position = new QlKeyPosition(row, (byte)bit);
        return row >= 0;
    }

    internal static bool TryMapText(char value, out ushort code)
    {
        // US/UK QL matrix and ROM shift table (Minerva M/tb/kbenc.asm).
        const string shifted = ")!@#$%^&*(<>_?+:\"~{|}";
        const string unshifted = "0123456789,.-/=;'`[\\]";
        int shiftIndex = shifted.IndexOf(value, StringComparison.Ordinal);
        int modifiers = 0;
        if (shiftIndex >= 0)
        {
            modifiers = 4;
            value = unshifted[shiftIndex];
        }
        else if (char.IsAsciiLetterUpper(value))
        {
            modifiers = 4;
            value = char.ToLowerInvariant(value);
        }

        Key key = value switch
        {
            >= 'a' and <= 'z' => Key.A + (value - 'a'),
            >= '0' and <= '9' => Key.D0 + (value - '0'),
            '[' => Key.OemOpenBrackets, ']' => Key.OemCloseBrackets, '\\' => Key.OemPipe,
            ';' => Key.OemSemicolon, '\'' => Key.OemQuotes, '`' => Key.OemTilde,
            ',' => Key.OemComma, '.' => Key.OemPeriod, '/' => Key.OemQuestion,
            '-' => Key.OemMinus, '=' => Key.OemPlus,
            '\t' => Key.Tab, '\r' or '\n' => Key.Enter, ' ' => Key.Space, '\u001B' => Key.Escape,
            '\b' or '\u2190' => Key.Left, '\u2191' => Key.Up, '\u2192' => Key.Right, '\u2193' => Key.Down,
            _ => Key.None
        };
        if (value == '\b') modifiers = 2; // The QL's delete-left chord is CTRL+Left.

        code = 0;
        if (!TryMap(key, out QlKeyPosition position)) return false;
        code = (ushort)((modifiers << 8) | ((7 - position.Row) << 3) | BitOperations.TrailingZeroCount(position.Bit));
        return true;
    }
}
