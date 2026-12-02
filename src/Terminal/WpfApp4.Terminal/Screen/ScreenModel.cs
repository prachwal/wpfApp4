namespace WpfApp4.Terminal.Screen;

internal sealed class ScreenModel
{
    public const int Rows = 24;
    public const int MaxColumns = 132;

    private readonly Cell[] _cells = new Cell[Rows * MaxColumns];
    private readonly LineAttribute[] _lineAttributes = new LineAttribute[Rows];

    public ScreenModel(int columns = 80)
    {
        ValidateColumns(columns);
        Columns = columns;
        Array.Fill(_cells, Cell.Blank);
        Array.Fill(_lineAttributes, LineAttribute.SingleWidth);
    }

    public int Columns { get; private set; }
    public long Version { get; private set; }

    public Cell this[int row, int col]
    {
        get => _cells[GetIndex(row, col)];
        set
        {
            var index = GetIndex(row, col);
            if (_cells[index] == value)
            {
                return;
            }

            _cells[index] = value;
            Version++;
        }
    }

    public LineAttribute GetLineAttribute(int row)
    {
        ValidateRow(row);
        return _lineAttributes[row];
    }

    public void SetLineAttribute(int row, LineAttribute attribute)
    {
        ValidateRow(row);
        if (_lineAttributes[row] == attribute)
        {
            return;
        }

        _lineAttributes[row] = attribute;
        Version++;
    }

    public void SetColumns(int columns)
    {
        ValidateColumns(columns);
        if (Columns == columns)
        {
            return;
        }

        Columns = columns;
        Version++;
    }

    public void Fill(int row, int fromCol, int toColInclusive, Cell cell)
    {
        ValidateRow(row);
        var start = Math.Max(0, fromCol);
        var end = Math.Min(Columns - 1, toColInclusive);
        if (start > end)
        {
            return;
        }

        var changed = false;
        var offset = row * MaxColumns;
        for (var col = start; col <= end; col++)
        {
            var index = offset + col;
            if (_cells[index] != cell)
            {
                _cells[index] = cell;
                changed = true;
            }
        }

        if (changed)
        {
            Version++;
        }
    }

    public void FillRows(int fromRow, int toRowInclusive, Cell cell, LineAttribute lineAttribute)
    {
        ValidateRowRange(fromRow, toRowInclusive);
        var changed = false;
        for (var row = fromRow; row <= toRowInclusive; row++)
        {
            var start = row * MaxColumns;
            for (var col = 0; col < MaxColumns; col++)
            {
                var index = start + col;
                if (_cells[index] != cell)
                {
                    _cells[index] = cell;
                    changed = true;
                }
            }

            if (_lineAttributes[row] != lineAttribute)
            {
                _lineAttributes[row] = lineAttribute;
                changed = true;
            }
        }

        if (changed)
        {
            Version++;
        }
    }

    public void ScrollUp(int top, int bottom, int lines, Cell blank) => Scroll(top, bottom, lines, blank, up: true);

    public void ScrollDown(int top, int bottom, int lines, Cell blank) => Scroll(top, bottom, lines, blank, up: false);

    public void CopyRow(int fromRow, int toRow)
    {
        ValidateRow(fromRow);
        ValidateRow(toRow);
        if (fromRow == toRow)
        {
            return;
        }

        var source = fromRow * MaxColumns;
        var destination = toRow * MaxColumns;
        var changed = _lineAttributes[fromRow] != _lineAttributes[toRow];
        for (var col = 0; col < MaxColumns; col++)
        {
            if (_cells[source + col] != _cells[destination + col])
            {
                changed = true;
            }
        }

        Array.Copy(_cells, source, _cells, destination, MaxColumns);
        _lineAttributes[toRow] = _lineAttributes[fromRow];
        if (changed)
        {
            Version++;
        }
    }

    public void CopyTo(ScreenSnapshot target, in CursorState cursor, in ScreenFlags flags)
    {
        ArgumentNullException.ThrowIfNull(target);
        Array.Copy(_cells, target.Cells, _cells.Length);
        Array.Copy(_lineAttributes, target.LineAttributes, _lineAttributes.Length);
        target.Columns = Columns;
        target.CursorRow = cursor.Row;
        target.CursorColumn = cursor.Column;
        target.CursorVisible = cursor.Visible;
        target.CursorStyle = cursor.Style;
        target.ReverseScreen = flags.ReverseScreen;
        target.SetUpActive = flags.SetUpActive;
        target.Brightness = flags.Brightness;
        target.Version = Version;

        var hasBlinkingCells = false;
        for (var row = 0; row < Rows && !hasBlinkingCells; row++)
        {
            var visibleColumns = _lineAttributes[row] == LineAttribute.SingleWidth ? Columns : Columns / 2;
            var end = row * MaxColumns + visibleColumns;
            for (var index = row * MaxColumns; index < end; index++)
            {
                if ((_cells[index].Attributes & CellAttributes.Blink) != 0)
                {
                    hasBlinkingCells = true;
                    break;
                }
            }
        }

        target.HasBlinkingCells = hasBlinkingCells;
    }

    private void Scroll(int top, int bottom, int lines, Cell blank, bool up)
    {
        ValidateRowRange(top, bottom);
        ArgumentOutOfRangeException.ThrowIfLessThan(lines, 1);

        var height = bottom - top + 1;
        var moveRows = Math.Min(lines, height);
        var changed = false;
        if (up)
        {
            var source = (top + moveRows) * MaxColumns;
            var destination = top * MaxColumns;
            var count = (height - moveRows) * MaxColumns;
            changed |= !RowsEqual(top, top + moveRows, height - moveRows);
            Array.Copy(_cells, source, _cells, destination, count);
            changed |= !AttributesEqual(top, top + moveRows, height - moveRows);
            Array.Copy(_lineAttributes, top + moveRows, _lineAttributes, top, height - moveRows);
            changed |= !RowsAre(top + height - moveRows, moveRows, blank, LineAttribute.SingleWidth);
            FillRowRange(top + height - moveRows, bottom, blank, LineAttribute.SingleWidth);
        }
        else
        {
            var source = top * MaxColumns;
            var destination = (top + moveRows) * MaxColumns;
            var count = (height - moveRows) * MaxColumns;
            changed |= !RowsEqual(top + moveRows, top, height - moveRows);
            Array.Copy(_cells, source, _cells, destination, count);
            changed |= !AttributesEqual(top + moveRows, top, height - moveRows);
            Array.Copy(_lineAttributes, top, _lineAttributes, top + moveRows, height - moveRows);
            changed |= !RowsAre(top, moveRows, blank, LineAttribute.SingleWidth);
            FillRowRange(top, top + moveRows - 1, blank, LineAttribute.SingleWidth);
        }

        if (changed)
        {
            Version++;
        }
    }

    private bool RowsEqual(int destination, int source, int count)
    {
        for (var row = 0; row < count; row++)
        {
            var destinationStart = (destination + row) * MaxColumns;
            var sourceStart = (source + row) * MaxColumns;
            for (var col = 0; col < MaxColumns; col++)
            {
                if (_cells[destinationStart + col] != _cells[sourceStart + col])
                {
                    return false;
                }
            }
        }
        return true;
    }

    private bool AttributesEqual(int destination, int source, int count)
    {
        for (var row = 0; row < count; row++)
        {
            if (_lineAttributes[destination + row] != _lineAttributes[source + row])
            {
                return false;
            }
        }
        return true;
    }

    private bool RowsAre(int firstRow, int count, Cell cell, LineAttribute attribute)
    {
        for (var row = firstRow; row < firstRow + count; row++)
        {
            if (_lineAttributes[row] != attribute)
            {
                return false;
            }
            var start = row * MaxColumns;
            for (var col = 0; col < MaxColumns; col++)
            {
                if (_cells[start + col] != cell)
                {
                    return false;
                }
            }
        }
        return true;
    }

    private void FillRowRange(int firstRow, int lastRow, Cell cell, LineAttribute attribute)
    {
        for (var row = firstRow; row <= lastRow; row++)
        {
            Array.Fill(_cells, cell, row * MaxColumns, MaxColumns);
            _lineAttributes[row] = attribute;
        }
    }

    private static int GetIndex(int row, int col)
    {
        ValidateRow(row);
        if ((uint)col >= MaxColumns)
        {
            throw new ArgumentOutOfRangeException(nameof(col));
        }
        return row * MaxColumns + col;
    }

    private static void ValidateRow(int row)
    {
        if ((uint)row >= Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }
    }

    private static void ValidateRowRange(int top, int bottom)
    {
        if ((uint)top >= Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(top));
        }

        if ((uint)bottom >= Rows || top > bottom)
        {
            throw new ArgumentOutOfRangeException(nameof(bottom));
        }
    }

    private static void ValidateColumns(int columns)
    {
        if (columns is not (80 or 132))
        {
            throw new ArgumentOutOfRangeException(nameof(columns));
        }
    }
}
