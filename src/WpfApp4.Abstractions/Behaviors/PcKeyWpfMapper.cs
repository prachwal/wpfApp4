using System.Windows.Input;
using WpfApp4.Emu.Abstractions.Keyboard;

namespace WpfApp4.Behaviors;

/// <summary>Translates WPF <see cref="Key"/> and <see cref="ModifierKeys"/> into canonical <see cref="PcKey"/> / <see cref="PcKeyModifiers"/>.</summary>
public static class PcKeyWpfMapper
{
    public static PcKeyModifiers ToPcModifiers(ModifierKeys modifiers)
    {
        PcKeyModifiers result = PcKeyModifiers.None;
        if ((modifiers & ModifierKeys.Shift) != 0) result |= PcKeyModifiers.Shift;
        if ((modifiers & ModifierKeys.Control) != 0) result |= PcKeyModifiers.Control;
        if ((modifiers & ModifierKeys.Alt) != 0) result |= PcKeyModifiers.Alt;
        if ((modifiers & ModifierKeys.Windows) != 0) result |= PcKeyModifiers.Meta;
        return result;
    }

    public static PcKey ToPcKey(Key key) => key switch
    {
        Key.A => PcKey.A, Key.B => PcKey.B, Key.C => PcKey.C, Key.D => PcKey.D, Key.E => PcKey.E,
        Key.F => PcKey.F, Key.G => PcKey.G, Key.H => PcKey.H, Key.I => PcKey.I, Key.J => PcKey.J,
        Key.K => PcKey.K, Key.L => PcKey.L, Key.M => PcKey.M, Key.N => PcKey.N, Key.O => PcKey.O,
        Key.P => PcKey.P, Key.Q => PcKey.Q, Key.R => PcKey.R, Key.S => PcKey.S, Key.T => PcKey.T,
        Key.U => PcKey.U, Key.V => PcKey.V, Key.W => PcKey.W, Key.X => PcKey.X, Key.Y => PcKey.Y,
        Key.Z => PcKey.Z,
        Key.D0 => PcKey.D0, Key.D1 => PcKey.D1, Key.D2 => PcKey.D2, Key.D3 => PcKey.D3, Key.D4 => PcKey.D4,
        Key.D5 => PcKey.D5, Key.D6 => PcKey.D6, Key.D7 => PcKey.D7, Key.D8 => PcKey.D8, Key.D9 => PcKey.D9,
        Key.F1 => PcKey.F1, Key.F2 => PcKey.F2, Key.F3 => PcKey.F3, Key.F4 => PcKey.F4,
        Key.F5 => PcKey.F5, Key.F6 => PcKey.F6, Key.F7 => PcKey.F7, Key.F8 => PcKey.F8,
        Key.F9 => PcKey.F9, Key.F10 => PcKey.F10, Key.F11 => PcKey.F11, Key.F12 => PcKey.F12,
        Key.Escape => PcKey.Escape,
        Key.Tab => PcKey.Tab,
        Key.CapsLock => PcKey.CapsLock,
        Key.Space => PcKey.Space,
        Key.Return => PcKey.Enter,
        Key.Back => PcKey.Backspace,
        Key.Insert => PcKey.Insert,
        Key.Delete => PcKey.Delete,
        Key.Home => PcKey.Home,
        Key.End => PcKey.End,
        Key.PageUp => PcKey.PageUp,
        Key.PageDown => PcKey.PageDown,
        Key.Left => PcKey.Left,
        Key.Up => PcKey.Up,
        Key.Right => PcKey.Right,
        Key.Down => PcKey.Down,
        Key.Pause => PcKey.Pause,
        Key.LeftShift => PcKey.LeftShift,
        Key.RightShift => PcKey.RightShift,
        Key.LeftCtrl => PcKey.LeftCtrl,
        Key.RightCtrl => PcKey.RightCtrl,
        Key.LeftAlt => PcKey.LeftAlt,
        Key.RightAlt => PcKey.RightAlt,
        Key.LWin => PcKey.LeftMeta,
        Key.RWin or Key.Apps => PcKey.RightMeta,
        Key.OemMinus => PcKey.OemMinus,
        Key.OemPlus => PcKey.OemPlus,
        Key.OemOpenBrackets => PcKey.OemOpenBrackets,
        Key.OemCloseBrackets => PcKey.OemCloseBrackets,
        Key.OemPipe => PcKey.OemPipe,
        Key.OemSemicolon => PcKey.OemSemicolon,
        Key.OemQuotes => PcKey.OemQuotes,
        Key.OemComma => PcKey.OemComma,
        Key.OemPeriod => PcKey.OemPeriod,
        Key.OemQuestion => PcKey.OemQuestion,
        Key.OemTilde => PcKey.OemTilde,
        Key.NumPad0 => PcKey.NumPad0, Key.NumPad1 => PcKey.NumPad1, Key.NumPad2 => PcKey.NumPad2,
        Key.NumPad3 => PcKey.NumPad3, Key.NumPad4 => PcKey.NumPad4, Key.NumPad5 => PcKey.NumPad5,
        Key.NumPad6 => PcKey.NumPad6, Key.NumPad7 => PcKey.NumPad7, Key.NumPad8 => PcKey.NumPad8,
        Key.NumPad9 => PcKey.NumPad9,
        _ => PcKey.None,
    };

    public static bool ForwardKeyDown(IMatrixKeyboard keyboard, Key key, ModifierKeys modifiers)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        PcKey pcKey = ToPcKey(key);
        return pcKey != PcKey.None && keyboard.SetPcKey(pcKey, ToPcModifiers(modifiers), true);
    }

    public static void ForwardKeyUp(IMatrixKeyboard keyboard, Key key)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        PcKey pcKey = ToPcKey(key);
        if (pcKey != PcKey.None)
        {
            keyboard.SetPcKey(pcKey, PcKeyModifiers.None, false);
        }
    }
}
