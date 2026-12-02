using WpfApp4.Terminal.Screen;

namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator
{
    internal void EraseCharactersForConPty(int count)
    {
        var lastColumn = LastColumn(_cursorRow);
        var remaining = lastColumn - _cursorColumn + 1;
        if (remaining <= 0) return;
        var eraseCount = Math.Min(count, remaining);
        _screen.Fill(_cursorRow, _cursorColumn, _cursorColumn + eraseCount - 1, Cell.Blank);
    }

    private void EraseDisplay(int mode)
    {
        if (mode is not (0 or 1 or 2)) return;
        _pendingWrap = false;
        int lastRow = ScreenModel.Rows - 1;
        int lastColumn = _screen.Columns - 1;
        switch (mode)
        {
            case 0:
                if (_cursorColumn == 0) _screen.FillRows(_cursorRow, _cursorRow, Cell.Blank, LineAttribute.SingleWidth);
                else _screen.Fill(_cursorRow, _cursorColumn, lastColumn, Cell.Blank);
                if (_cursorRow < lastRow) _screen.FillRows(_cursorRow + 1, lastRow, Cell.Blank, LineAttribute.SingleWidth);
                break;
            case 1:
                if (_cursorRow > 0) _screen.FillRows(0, _cursorRow - 1, Cell.Blank, LineAttribute.SingleWidth);
                if (_cursorColumn == LastColumn(_cursorRow)) _screen.FillRows(_cursorRow, _cursorRow, Cell.Blank, LineAttribute.SingleWidth);
                else _screen.Fill(_cursorRow, 0, _cursorColumn, Cell.Blank);
                break;
            case 2:
                _screen.FillRows(0, lastRow, Cell.Blank, LineAttribute.SingleWidth);
                break;
        }
    }

    private void EraseLine(int mode)
    {
        if (mode is not (0 or 1 or 2)) return;
        _pendingWrap = false;
        int lastColumn = _screen.Columns - 1;
        switch (mode)
        {
            case 0: _screen.Fill(_cursorRow, _cursorColumn, lastColumn, Cell.Blank); break;
            case 1: _screen.Fill(_cursorRow, 0, _cursorColumn, Cell.Blank); break;
            case 2: _screen.Fill(_cursorRow, 0, lastColumn, Cell.Blank); break;
        }
    }
}
