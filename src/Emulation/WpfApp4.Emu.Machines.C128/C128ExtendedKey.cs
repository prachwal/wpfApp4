namespace WpfApp4.Emu.Machines.C128;

/// <summary>Additional C128 matrix keys. Values encode K0–K2 times eight plus the CIA row.</summary>
public enum C128ExtendedKey
{
    Help = 0, Keypad8 = 1, Keypad5 = 2, Tab = 3, Keypad2 = 4, Keypad4 = 5, Keypad7 = 6, Keypad1 = 7,
    Escape = 8, KeypadPlus = 9, KeypadMinus = 10, LineFeed = 11, KeypadEnter = 12, Keypad6 = 13, Keypad9 = 14, Keypad3 = 15,
    Alt = 16, Keypad0 = 17, KeypadDecimal = 18, CursorUp = 19, CursorDown = 20, CursorLeft = 21, CursorRight = 22, NoScroll = 23
}
