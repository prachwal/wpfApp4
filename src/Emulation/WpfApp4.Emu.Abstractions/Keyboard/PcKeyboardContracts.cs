namespace WpfApp4.Emu.Abstractions.Keyboard;

/// <summary>Canonical PC AT physical/logical keys independent of UI framework.</summary>
public enum PcKey
{
    None = 0,
    A, B, C, D, E, F, G, H, I, J, K, L, M,
    N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    Escape, Tab, CapsLock, Space, Enter, Backspace,
    Insert, Delete, Home, End, PageUp, PageDown,
    Left, Up, Right, Down, Pause,
    LeftShift, RightShift,
    LeftCtrl, RightCtrl,
    LeftAlt, RightAlt,
    /// <summary>Left Super/Windows key (commonly mapped to Left Amiga, Commodore C=, or Meta).</summary>
    LeftMeta,
    /// <summary>Right Super/Windows/Menu key (commonly mapped to Right Amiga or Meta).</summary>
    RightMeta,
    OemMinus,
    OemPlus,
    OemOpenBrackets,
    OemCloseBrackets,
    OemPipe,
    OemSemicolon,
    OemQuotes,
    OemComma,
    OemPeriod,
    OemQuestion,
    OemTilde,
    NumPad0, NumPad1, NumPad2, NumPad3, NumPad4,
    NumPad5, NumPad6, NumPad7, NumPad8, NumPad9,
}

/// <summary>Canonical PC AT modifier state accompanying a key event.</summary>
[Flags]
public enum PcKeyModifiers : uint
{
    None = 0,
    Shift = 1 << 0,
    Control = 1 << 1,
    Alt = 1 << 2,
    Meta = 1 << 3,
}

/// <summary>A single row/column intersection in an emulated machine keyboard matrix.</summary>
public readonly record struct MatrixKeyPosition(int Row, int Column);

/// <summary>A machine matrix target for a PC key or key combination, with optional machine modifier (e.g. Shift, Ctrl, Commodore, Amiga).</summary>
public readonly record struct MatrixKeyChord(MatrixKeyPosition Primary, MatrixKeyPosition? Modifier = null);

/// <summary>Shared contract for emulated machines that accept canonical PC AT keys and combinations.</summary>
public interface IMatrixKeyboard
{
    /// <summary>Presses or releases a PC key with active PC modifiers. Returns true when mapped by this machine.</summary>
    bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed);

    /// <summary>Releases all currently held keys (e.g. when the emulator screen loses focus).</summary>
    void ReleaseAllKeys();
}

/// <summary>Parses legacy key-name strings (WPF Key.ToString() or character aliases) into <see cref="PcKey"/>.</summary>
public static class PcKeyParser
{
    public static bool TryParse(string? keyName, out PcKey key)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            key = PcKey.None;
            return false;
        }

        string normalized = keyName.Trim().ToUpperInvariant();
        key = normalized switch
        {
            "A" => PcKey.A, "B" => PcKey.B, "C" => PcKey.C, "D" => PcKey.D, "E" => PcKey.E,
            "F" => PcKey.F, "G" => PcKey.G, "H" => PcKey.H, "I" => PcKey.I, "J" => PcKey.J,
            "K" => PcKey.K, "L" => PcKey.L, "M" => PcKey.M, "N" => PcKey.N, "O" => PcKey.O,
            "P" => PcKey.P, "Q" => PcKey.Q, "R" => PcKey.R, "S" => PcKey.S, "T" => PcKey.T,
            "U" => PcKey.U, "V" => PcKey.V, "W" => PcKey.W, "X" => PcKey.X, "Y" => PcKey.Y,
            "Z" => PcKey.Z,
            "D0" or "0" => PcKey.D0, "D1" or "1" => PcKey.D1, "D2" or "2" => PcKey.D2,
            "D3" or "3" => PcKey.D3, "D4" or "4" => PcKey.D4, "D5" or "5" => PcKey.D5,
            "D6" or "6" => PcKey.D6, "D7" or "7" => PcKey.D7, "D8" or "8" => PcKey.D8,
            "D9" or "9" => PcKey.D9,
            "F1" => PcKey.F1, "F2" => PcKey.F2, "F3" => PcKey.F3, "F4" => PcKey.F4,
            "F5" => PcKey.F5, "F6" => PcKey.F6, "F7" => PcKey.F7, "F8" => PcKey.F8,
            "F9" => PcKey.F9, "F10" => PcKey.F10, "F11" => PcKey.F11, "F12" => PcKey.F12,
            "ESCAPE" or "ESC" => PcKey.Escape,
            "TAB" => PcKey.Tab,
            "CAPSLOCK" or "CAPITAL" => PcKey.CapsLock,
            "SPACE" or " " => PcKey.Space,
            "RETURN" or "ENTER" => PcKey.Enter,
            "BACK" or "BACKSPACE" => PcKey.Backspace,
            "INSERT" => PcKey.Insert,
            "DELETE" or "DEL" => PcKey.Delete,
            "HOME" => PcKey.Home,
            "END" => PcKey.End,
            "PAGEUP" or "PRIOR" => PcKey.PageUp,
            "PAGEDOWN" or "NEXT" => PcKey.PageDown,
            "LEFT" => PcKey.Left,
            "UP" => PcKey.Up,
            "RIGHT" => PcKey.Right,
            "DOWN" => PcKey.Down,
            "PAUSE" or "BREAK" => PcKey.Pause,
            "LEFTSHIFT" or "SHIFT" => PcKey.LeftShift,
            "RIGHTSHIFT" => PcKey.RightShift,
            "LEFTCTRL" or "CTRL" => PcKey.LeftCtrl,
            "RIGHTCTRL" => PcKey.RightCtrl,
            "LEFTALT" or "ALT" or "COMMODORE" => PcKey.LeftAlt,
            "RIGHTALT" => PcKey.RightAlt,
            "LWIN" or "LEFTMETA" or "LEFTAMIGA" => PcKey.LeftMeta,
            "RWIN" or "RIGHTMETA" or "RIGHTAMIGA" or "APPS" => PcKey.RightMeta,
            "OEMMINUS" or "-" => PcKey.OemMinus,
            "OEMPLUS" or "=" => PcKey.OemPlus,
            "OEMOPENBRACKETS" or "[" => PcKey.OemOpenBrackets,
            "OEMCLOSEBRACKETS" or "]" => PcKey.OemCloseBrackets,
            "OEMPIPE" or "OEMBACKSLASH" or "\\" => PcKey.OemPipe,
            "OEMSEMICOLON" or ";" => PcKey.OemSemicolon,
            "OEMQUOTES" or "'" => PcKey.OemQuotes,
            "OEMCOMMA" or "," => PcKey.OemComma,
            "OEMPERIOD" or "." => PcKey.OemPeriod,
            "OEMQUESTION" or "/" => PcKey.OemQuestion,
            "OEMTILDE" or "OEM3" or "`" => PcKey.OemTilde,
            "NUMPAD0" => PcKey.NumPad0, "NUMPAD1" => PcKey.NumPad1, "NUMPAD2" => PcKey.NumPad2,
            "NUMPAD3" => PcKey.NumPad3, "NUMPAD4" => PcKey.NumPad4, "NUMPAD5" => PcKey.NumPad5,
            "NUMPAD6" => PcKey.NumPad6, "NUMPAD7" => PcKey.NumPad7, "NUMPAD8" => PcKey.NumPad8,
            "NUMPAD9" => PcKey.NumPad9,
            _ => PcKey.None,
        };

        return key != PcKey.None;
    }
}
