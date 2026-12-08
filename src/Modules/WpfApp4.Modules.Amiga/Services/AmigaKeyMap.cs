using System.Windows.Input;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Modules.Amiga.Services;

/// <summary>Host keys and typed characters to A500 raw key codes (US layout; Hardware Reference Manual, appendix G).</summary>
public static class AmigaKeyMap
{
    public const byte LeftShift = 0x60;

    // Index = raw code. A space marks a code with no plain character at that position.
    private const string Plain = "`1234567890-=\\  qwertyuiop[]    asdfghjkl;'      zxcvbnm,./";
    private const string Shifted = "~!@#$%^&*()_+|  QWERTYUIOP{}    ASDFGHJKL:\"      ZXCVBNM<>?";

    /// <summary>The physical key, by position; null for a key the A500 does not have.</summary>
    public static byte? RawCode(Key key) => key switch
    {
        >= Key.A and <= Key.Z => (byte)Plain.IndexOf((char)('a' + (key - Key.A))),
        >= Key.D1 and <= Key.D9 => (byte)(0x01 + (key - Key.D1)),
        Key.D0 => 0x0A,
        Key.OemTilde => 0x00, Key.OemMinus => 0x0B, Key.OemPlus => 0x0C, Key.OemPipe => 0x0D,
        Key.OemOpenBrackets => 0x1A, Key.OemCloseBrackets => 0x1B, Key.OemSemicolon => 0x29, Key.OemQuotes => 0x2A,
        Key.OemComma => 0x38, Key.OemPeriod => 0x39, Key.OemQuestion => 0x3A,
        Key.NumPad0 => 0x0F, Key.NumPad1 => 0x1D, Key.NumPad2 => 0x1E, Key.NumPad3 => 0x1F, Key.NumPad4 => 0x2D,
        Key.NumPad5 => 0x2E, Key.NumPad6 => 0x2F, Key.NumPad7 => 0x3D, Key.NumPad8 => 0x3E, Key.NumPad9 => 0x3F,
        Key.Decimal => 0x3C, Key.Subtract => 0x4A, Key.Divide => 0x5C, Key.Multiply => 0x5D, Key.Add => 0x5E,
        Key.Space => 0x40, Key.Back => 0x41, Key.Tab => 0x42, Key.Enter => 0x44, Key.Escape => 0x45, Key.Delete => 0x46,
        Key.Up => 0x4C, Key.Down => 0x4D, Key.Right => 0x4E, Key.Left => 0x4F,
        >= Key.F1 and <= Key.F10 => (byte)(0x50 + (key - Key.F1)),
        Key.Insert => 0x5F, // Help
        Key.LeftShift => LeftShift, Key.RightShift => 0x61, Key.CapsLock => AmigaKeyboard.CapsLock,
        Key.LeftCtrl or Key.RightCtrl => 0x63, Key.LeftAlt => 0x64, Key.RightAlt => 0x65,
        Key.PageUp or Key.LWin => 0x66,   // left Amiga
        Key.PageDown or Key.RWin => 0x67, // right Amiga
        _ => null,
    };

    /// <summary>The key (and whether Shift is needed) that types a character.</summary>
    public static bool TryGetCharacter(char character, out byte code, out bool shift)
    {
        shift = false;
        int special = character switch
        {
            ' ' => 0x40, '\b' => 0x41, '\t' => 0x42, '\r' or '\n' => 0x44, '\u001B' => 0x45,
            '↑' => 0x4C, '↓' => 0x4D, '→' => 0x4E, '←' => 0x4F,
            _ => -1,
        };
        if (special < 0)
        {
            special = Plain.IndexOf(character);
            if (special < 0)
            {
                special = Shifted.IndexOf(character);
                shift = special >= 0;
            }
        }

        code = (byte)Math.Max(special, 0);
        return special >= 0;
    }
}
