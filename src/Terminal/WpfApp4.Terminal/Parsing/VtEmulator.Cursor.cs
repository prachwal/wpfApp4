using WpfApp4.Terminal.Screen;

namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator
{
    public void Execute(byte control)
    {
        switch (control)
        {
            case 0x05: SendAnswerback(); break;
            case 0x07: _events.Bell(); break;
            case 0x08: Backspace(); break;
            case 0x09: HorizontalTab(); break;
            case 0x0A:
            case 0x0B:
            case 0x0C: LineFeed(); break;
            case 0x0D:
                _cursorColumn = 0;
                _pendingWrap = false;
                break;
            case 0x0E: _useG1 = true; break;
            case 0x0F: _useG1 = false; break;
            case 0x11:
            case 0x13:
                break;
            case 0x1A: PrintErrorCharacter(); break;
        }
    }

    private void Backspace()
    {
        if (_pendingWrap) _cursorColumn = Math.Max(0, LastColumn(_cursorRow) - 1);
        else if (_cursorColumn > 0) _cursorColumn--;
        _pendingWrap = false;
    }

    private void LineFeed()
    {
        if (_newLineMode) _cursorColumn = 0;
        Index();
        _pendingWrap = false;
    }

    private void Index()
    {
        _pendingWrap = false;
        if (_cursorRow == _bottomMargin)
        {
            _screen.ScrollUp(_topMargin, _bottomMargin, 1, Cell.Blank);
            _events.Scrolled(1);
        }
        else if (_cursorRow < ScreenModel.Rows - 1)
        {
            _cursorRow++;
        }

        ClampCursorColumn();
    }

    private void ReverseIndex()
    {
        if (_cursorRow == _topMargin)
        {
            _screen.ScrollDown(_topMargin, _bottomMargin, 1, Cell.Blank);
            _events.Scrolled(1);
        }
        else if (_cursorRow > 0)
        {
            _cursorRow--;
        }

        ClampCursorColumn();
        _pendingWrap = false;
    }

    private void MoveVertical(int amount)
    {
        int lower = _cursorRow >= _topMargin ? _topMargin : 0;
        int upper = _cursorRow <= _bottomMargin ? _bottomMargin : ScreenModel.Rows - 1;
        _cursorRow = Math.Clamp(_cursorRow + amount, lower, upper);
        ClampCursorColumn();
        _pendingWrap = false;
    }

    private void MoveHorizontal(int amount)
    {
        _cursorColumn = Math.Clamp(_cursorColumn + amount, 0, LastColumn(_cursorRow));
        _pendingWrap = false;
    }

    private void SetCursorPosition(int row, int column)
    {
        int destinationRow = row - 1 + (_originMode ? _topMargin : 0);
        if (_originMode) destinationRow = Math.Clamp(destinationRow, _topMargin, _bottomMargin);
        else destinationRow = Math.Clamp(destinationRow, 0, ScreenModel.Rows - 1);
        _cursorRow = destinationRow;
        _cursorColumn = Math.Clamp(column - 1, 0, LastColumn(_cursorRow));
        _pendingWrap = false;
    }

    private void ClampCursorColumn() => _cursorColumn = Math.Min(_cursorColumn, LastColumn(_cursorRow));
}
