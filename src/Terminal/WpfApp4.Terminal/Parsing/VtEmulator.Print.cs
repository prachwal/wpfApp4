using WpfApp4.Terminal.Screen;

namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator
{
    // perf-reviewed 2026-12-02: one bounds-checked cell store and a cursor step, no allocation; cell is a 3-byte struct. Not measured alone; the mixed-traffic benchmark (VtParserPerformanceTests) is dominated by screen scroll and erase work, not by Print.
    public void Print(byte code)
    {
        if (code is < 0x20 or > 0x7E) return;

        int lastColumn = LastColumn(_cursorRow);
        if (_pendingWrap && _autoWrap)
        {
            _cursorColumn = 0;
            Index();
            _pendingWrap = false;
            lastColumn = LastColumn(_cursorRow);
        }

        _screen[_cursorRow, _cursorColumn] = new Cell(code, ActiveCharacterSet, _currentAttributes);
        if (_cursorColumn < lastColumn) _cursorColumn++;
        else if (_autoWrap) _pendingWrap = true;
    }

    private CharSet ActiveCharacterSet => _vt52Graphics ? CharSet.DecSpecialGraphics : _useG1 ? _g1 : _g0;

    private void PrintErrorCharacter()
    {
        int lastColumn = LastColumn(_cursorRow);
        if (_pendingWrap && _autoWrap)
        {
            _cursorColumn = 0;
            Index();
            _pendingWrap = false;
            lastColumn = LastColumn(_cursorRow);
        }

        _screen[_cursorRow, _cursorColumn] = new Cell((byte)'a', CharSet.DecSpecialGraphics, _currentAttributes);
        if (_cursorColumn < lastColumn) _cursorColumn++;
        else if (_autoWrap) _pendingWrap = true;
    }
}
