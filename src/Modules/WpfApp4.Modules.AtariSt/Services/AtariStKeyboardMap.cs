using System.Windows.Input;

namespace WpfApp4.Modules.AtariSt.Services;

internal static class AtariStKeyboardMap
{
    private static readonly byte[] LetterScancodes = [0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26,
        0x32, 0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C];
    private static readonly byte[] KeypadScancodes = [0x70, 0x6D, 0x6E, 0x6F, 0x6A, 0x6B, 0x6C, 0x67, 0x68, 0x69];

    public static bool TryGetScancode(Key key, out byte scancode)
    {
        if (key is >= Key.A and <= Key.Z)
        {
            scancode = LetterScancodes[(int)key - (int)Key.A];
            return true;
        }
        if (key is >= Key.D0 and <= Key.D9)
        {
            int digit = (int)key - (int)Key.D0;
            scancode = digit == 0 ? (byte)0x0B : (byte)(0x01 + digit);
            return true;
        }
        if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            scancode = KeypadScancodes[(int)key - (int)Key.NumPad0];
            return true;
        }
        if (key is >= Key.F1 and <= Key.F10)
        {
            scancode = (byte)(0x3B + (int)key - (int)Key.F1);
            return true;
        }
        scancode = key switch
        {
            Key.Escape => 0x01,
            Key.Back => 0x0E,
            Key.Tab => 0x0F,
            Key.Enter => 0x1C,
            Key.LeftCtrl or Key.RightCtrl => 0x1D,
            Key.LeftShift => 0x2A,
            Key.RightShift => 0x36,
            Key.LeftAlt or Key.RightAlt => 0x38,
            Key.CapsLock => 0x3A,
            Key.Space => 0x39,
            Key.Home or Key.Clear => 0x47,
            Key.Up => 0x48,
            Key.Left => 0x4B,
            Key.Right => 0x4D,
            Key.Down => 0x50,
            Key.Insert => 0x52,
            Key.Delete => 0x53,
            Key.Help => 0x62,
            Key.OemTilde => 0x29,
            Key.OemMinus => 0x0C,
            Key.OemPlus => 0x0D,
            Key.OemPipe => 0x2B,
            Key.OemOpenBrackets => 0x1A,
            Key.OemCloseBrackets => 0x1B,
            Key.OemSemicolon => 0x27,
            Key.OemQuotes => 0x28,
            Key.OemComma => 0x33,
            Key.OemPeriod => 0x34,
            Key.OemQuestion => 0x35,
            Key.Multiply => 0x66,
            Key.Add => 0x4E,
            Key.Subtract => 0x4A,
            Key.Divide => 0x65,
            Key.Decimal => 0x71,
            _ => 0
        };
        return scancode != 0;
    }
}
