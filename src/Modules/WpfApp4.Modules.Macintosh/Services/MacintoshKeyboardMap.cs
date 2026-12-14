using System.Windows.Input;

namespace WpfApp4.Modules.Macintosh.Services;

/// <summary>Maps the US host keyboard to raw M0110/M0110A key codes (Apple drawing 062-0161-B, Appendix 5.1.2).</summary>
internal static class MacintoshKeyboardMap
{
    public static bool TryGetKeyCode(Key key, out byte keyCode)
    {
        keyCode = key switch
        {
            Key.A => 0x01, Key.S => 0x03, Key.D => 0x05, Key.F => 0x07, Key.H => 0x09, Key.G => 0x0B,
            Key.Z => 0x0D, Key.X => 0x0F, Key.C => 0x11, Key.V => 0x13, Key.B => 0x17,
            Key.Q => 0x19, Key.W => 0x1B, Key.E => 0x1D, Key.R => 0x1F, Key.Y => 0x21, Key.T => 0x23,
            Key.I => 0x45, Key.U => 0x41, Key.O => 0x3F, Key.P => 0x47,
            Key.J => 0x4D, Key.K => 0x51, Key.L => 0x4B, Key.N => 0x5B, Key.M => 0x5D,
            Key.D1 => 0x25, Key.D2 => 0x27, Key.D3 => 0x29, Key.D4 => 0x2B, Key.D5 => 0x2F,
            Key.D6 => 0x2D, Key.D7 => 0x35, Key.D8 => 0x39, Key.D9 => 0x33, Key.D0 => 0x3B,
            Key.OemMinus => 0x37, Key.OemPlus => 0x31, Key.OemOpenBrackets => 0x43, Key.OemCloseBrackets => 0x3D,
            Key.OemSemicolon => 0x53, Key.OemQuotes => 0x4F, Key.OemComma => 0x57, Key.OemPeriod => 0x5F,
            Key.OemQuestion => 0x59, Key.OemPipe => 0x55, Key.OemTilde => 0x3F,
            Key.LeftShift or Key.RightShift => 0x71,
            Key.LeftCtrl or Key.RightCtrl or Key.LWin or Key.RWin => 0x6F,
            Key.LeftAlt or Key.RightAlt => 0x75,
            Key.CapsLock => 0x73,
            Key.Space => 0x63,
            Key.Tab => 0x61,
            Key.Enter => 0x49,
            Key.Back => 0x67,
            _ => 0
        };

        return keyCode != 0;
    }
}
