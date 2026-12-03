using System.Windows.Input;
using WpfApp4.Terminal.Keyboard;

namespace WpfApp4.Modules.Terminal.Services;

/// <summary>Maps WPF keys to VT100 keys. Keys that are plain text (letters, digits) are not here: they arrive as text input.</summary>
public static class TerminalKeyMap
{
    public static bool TryMap(Key key, out VtKey vtKey)
    {
        vtKey = key switch
        {
            Key.Up => VtKey.Up,
            Key.Down => VtKey.Down,
            Key.Left => VtKey.Left,
            Key.Right => VtKey.Right,
            Key.Enter => VtKey.Enter,
            Key.Back => VtKey.Backspace,
            Key.Delete => VtKey.Delete,
            Key.Tab => VtKey.Tab,
            Key.Escape => VtKey.Escape,
            Key.F1 => VtKey.Pf1,
            Key.F2 => VtKey.Pf2,
            Key.F3 => VtKey.Pf3,
            Key.F4 => VtKey.Pf4,
            Key.NumPad0 => VtKey.Keypad0,
            Key.NumPad1 => VtKey.Keypad1,
            Key.NumPad2 => VtKey.Keypad2,
            Key.NumPad3 => VtKey.Keypad3,
            Key.NumPad4 => VtKey.Keypad4,
            Key.NumPad5 => VtKey.Keypad5,
            Key.NumPad6 => VtKey.Keypad6,
            Key.NumPad7 => VtKey.Keypad7,
            Key.NumPad8 => VtKey.Keypad8,
            Key.NumPad9 => VtKey.Keypad9,
            Key.Subtract => VtKey.KeypadMinus,
            Key.Add => VtKey.KeypadComma,
            Key.Decimal => VtKey.KeypadPeriod,
            _ => (VtKey)(-1),
        };
        return (int)vtKey >= 0;
    }
}
