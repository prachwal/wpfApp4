namespace WpfApp4.Terminal.Screen;

internal readonly record struct CursorState(int Row, int Column, bool Visible, CursorStyle Style);

internal readonly record struct ScreenFlags(bool ReverseScreen, bool SetUpActive, int Brightness);
