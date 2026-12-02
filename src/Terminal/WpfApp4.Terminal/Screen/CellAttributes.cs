namespace WpfApp4.Terminal.Screen;

[Flags]
public enum CellAttributes : byte { None = 0, Bold = 1, Underline = 2, Blink = 4, Reverse = 8 }
