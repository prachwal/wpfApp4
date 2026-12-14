using System.Windows.Input;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Modules.AppleLisa.Services;

internal static class AppleLisaKeyboardMap
{
    public static bool TryGetKeyCode(Key key, out byte keyCode)
    {
        if (key is >= Key.A and <= Key.Z)
            return LisaKeyboard.TryMap((char)('a' + (int)key - (int)Key.A), out keyCode);
        if (key is >= Key.D0 and <= Key.D9)
            return LisaKeyboard.TryMap((char)('0' + (int)key - (int)Key.D0), out keyCode);
        if (key is >= Key.NumPad0 and <= Key.NumPad9)
            return LisaKeyboard.TryMap((char)('0' + (int)key - (int)Key.NumPad0), out keyCode);

        char character = key switch
        {
            Key.Oem3 => '`',
            Key.OemMinus => '-',
            Key.OemPlus => '=',
            Key.OemOpenBrackets => '[',
            Key.Oem6 => ']',
            Key.Oem5 => '\\',
            Key.Oem1 => ';',
            Key.OemQuotes => '\'',
            Key.OemComma => ',',
            Key.OemPeriod => '.',
            Key.Oem2 => '/',
            Key.Space => ' ',
            Key.Enter => '\r',
            Key.Back => '\b',
            Key.Tab => '\t',
            Key.Escape => '\u001B',
            Key.Left => '\u2190',
            Key.Right => '\u2192',
            Key.Up => '\u2191',
            Key.Down => '\u2193',
            _ => '\0'
        };
        if (character != '\0') return LisaKeyboard.TryMap(character, out keyCode);

        byte rawCode = key switch
        {
            Key.LeftShift or Key.RightShift => LisaKeyboard.KeyShift,
            Key.LeftAlt or Key.RightAlt => LisaKeyboard.KeyOption,
            Key.LWin or Key.RWin => LisaKeyboard.KeyCommand,
            Key.CapsLock => LisaKeyboard.KeyCapsLock,
            _ => 0
        };
        keyCode = rawCode == 0 ? (byte)0 : (byte)(LisaKeyboard.KeyDown | rawCode);
        return rawCode != 0;
    }
}
