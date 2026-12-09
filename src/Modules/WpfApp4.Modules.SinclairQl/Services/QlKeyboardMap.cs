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
            Key.OemQuotes => (2, 0x80), Key.OemComma => (2, 0x40), Key.OemPeriod => (2, 0x04),
            Key.OemQuestion => (7, 0x20), Key.Oem102 => (7, 0x80), Key.OemTilde => (2, 0x20),
            _ => (-1, 0)
        };
        position = new QlKeyPosition(row, (byte)bit);
        return row >= 0;
    }

    public static bool IsCharacterKey(Key key) => key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9
        or Key.OemOpenBrackets or Key.OemCloseBrackets or Key.OemMinus or Key.OemPlus or Key.OemPipe
        or Key.OemSemicolon or Key.OemQuotes or Key.OemComma or Key.OemPeriod or Key.OemQuestion or Key.Oem102 or Key.OemTilde;
}
