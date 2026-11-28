using System.Text;

namespace WpfApp4.Emu.Abstractions.Terminal;

/// <summary>80x25 dumb terminal fed by the console output: printable ASCII, CR, LF, tab and backspace.</summary>
public sealed class TextScreen
{
    public const int Columns = 80;
    public const int Rows = 25;

    private readonly byte[] _cells = CreateBlank();

    public int CursorColumn { get; private set; }

    public int CursorRow { get; private set; }

    public ReadOnlySpan<byte> Cells => _cells;

    public void Write(byte value)
    {
        switch (value)
        {
            case (byte)'\r':
                CursorColumn = 0;
                break;
            case (byte)'\n':
                LineFeed();
                break;
            case (byte)'\t':
                // Tab stops every eight columns; the last stop leaves the cursor in the last column.
                CursorColumn = Math.Min(Columns - 1, (CursorColumn & ~7) + 8);
                break;
            case 0x08:
                CursorColumn = Math.Max(0, CursorColumn - 1);
                break;
            case >= 0x20 and < 0x7F:
                _cells[(CursorRow * Columns) + CursorColumn] = value;
                if (++CursorColumn == Columns)
                {
                    CursorColumn = 0;
                    LineFeed();
                }

                break;
        }
    }

    public void Clear()
    {
        Array.Fill(_cells, (byte)' ');
        CursorColumn = 0;
        CursorRow = 0;
    }

    public void Restore(ReadOnlySpan<byte> cells, int cursorColumn, int cursorRow)
    {
        if (cells.Length != Columns * Rows)
        {
            throw new ArgumentException("The screen must have 80x25 cells.", nameof(cells));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(cursorColumn);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cursorColumn, Columns);
        ArgumentOutOfRangeException.ThrowIfNegative(cursorRow);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cursorRow, Rows);
        cells.CopyTo(_cells);
        CursorColumn = cursorColumn;
        CursorRow = cursorRow;
    }

    /// <summary>Screen text with trailing spaces and trailing empty lines removed, lines separated by '\n'.</summary>
    public string ReadText()
    {
        StringBuilder text = new();
        for (int row = 0; row < Rows; row++)
        {
            text.Append(Encoding.ASCII.GetString(_cells, row * Columns, Columns).TrimEnd()).Append('\n');
        }

        return text.ToString().TrimEnd('\n');
    }

    private static byte[] CreateBlank()
    {
        byte[] cells = new byte[Columns * Rows];
        Array.Fill(cells, (byte)' ');
        return cells;
    }

    private void LineFeed()
    {
        if (CursorRow < Rows - 1)
        {
            CursorRow++;
            return;
        }

        Array.Copy(_cells, Columns, _cells, 0, Columns * (Rows - 1));
        Array.Fill(_cells, (byte)' ', Columns * (Rows - 1), Columns);
    }
}
