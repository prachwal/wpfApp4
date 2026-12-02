using WpfApp4.Terminal.Screen;

namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator
{
    public void Vt52Dispatch(byte final)
    {
        switch (final)
        {
            case (byte)'A': MoveVertical(-1); break;
            case (byte)'B': MoveVertical(1); break;
            case (byte)'C': MoveHorizontal(1); break;
            case (byte)'D': MoveHorizontal(-1); break;
            case (byte)'F': SetMode(ref _vt52Graphics, true); break;
            case (byte)'G': SetMode(ref _vt52Graphics, false); break;
            case (byte)'H':
                _cursorRow = 0;
                _cursorColumn = 0;
                _pendingWrap = false;
                break;
            case (byte)'I': ReverseIndex(); break;
            case (byte)'J': EraseDisplay(0); break;
            case (byte)'K': EraseLine(0); break;
            case (byte)'Z':
                Span<byte> answer = stackalloc byte[] { 0x1B, (byte)'/', (byte)'Z' };
                _events.HostOutput(answer);
                break;
            case (byte)'=': SetMode(ref _keypadApplication, true); break;
            case (byte)'>': SetMode(ref _keypadApplication, false); break;
            case (byte)'<':
                SetMode(ref _vt52Graphics, false);
                SetMode(ref _ansiMode, true);
                break;
        }
    }

    public void Vt52DirectCursor(int row, int column)
    {
        if (row is >= 1 and <= ScreenModel.Rows) _cursorRow = row - 1;
        int lastColumn = LastColumn(_cursorRow);
        _cursorColumn = column is < 1 || column - 1 > lastColumn ? lastColumn : column - 1;
        _pendingWrap = false;
    }
}
