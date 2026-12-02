namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator
{
    private void HorizontalTab()
    {
        int lastColumn = LastColumn(_cursorRow);
        for (int column = _cursorColumn + 1; column <= lastColumn; column++)
        {
            if (_tabStops[column])
            {
                _cursorColumn = column;
                _pendingWrap = false;
                return;
            }
        }

        _cursorColumn = lastColumn;
        _pendingWrap = false;
    }

    private void ClearTabStops(int mode)
    {
        if (mode == 0) _tabStops[_cursorColumn] = false;
        else if (mode == 3) Array.Clear(_tabStops);
    }
}
