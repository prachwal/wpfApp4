namespace WpfApp4.Terminal.Screen;

public readonly record struct Cell(byte Code, CharSet Set, CellAttributes Attributes)
{
    public static readonly Cell Blank = new((byte)' ', CharSet.UsAscii, CellAttributes.None);
}
