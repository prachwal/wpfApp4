namespace WpfApp4.Terminal.Screen;

public sealed class ScreenSnapshot
{
    public const int MaxColumns = 132;
    public const int Rows = 24;

    public int Columns { get; internal set; }
    public Cell[] Cells { get; } = new Cell[Rows * MaxColumns];
    public LineAttribute[] LineAttributes { get; } = new LineAttribute[Rows];
    public int CursorRow { get; internal set; }
    public int CursorColumn { get; internal set; }
    public bool CursorVisible { get; internal set; }
    public CursorStyle CursorStyle { get; internal set; }
    public bool ReverseScreen { get; internal set; }
    public bool SetUpActive { get; internal set; }
    public int Brightness { get; internal set; }
    public bool HasBlinkingCells { get; internal set; }
    public long Version { get; internal set; }
}
