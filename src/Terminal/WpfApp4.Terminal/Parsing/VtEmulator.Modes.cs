using WpfApp4.Terminal.Screen;

namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator
{
    private void DispatchLeds(ReadOnlySpan<int> parameters)
    {
        if (parameters.IsEmpty)
        {
            _led1 = _led2 = _led3 = _led4 = false;
            _events.ModeChanged();
            return;
        }

        for (var index = 0; index < parameters.Length; index++)
        {
            var value = parameters[index] < 0 ? 0 : parameters[index];
            switch (value)
            {
                case 0: _led1 = _led2 = _led3 = _led4 = false; break;
                case 1: _led1 = true; break;
                case 2: _led2 = true; break;
                case 3: _led3 = true; break;
                case 4: _led4 = true; break;
            }
        }
        _events.ModeChanged();
    }

    private void DispatchDeviceTest(ReadOnlySpan<int> parameters)
    {
        if (parameters.Length < 2 || parameters[0] != 2) return;
        ResetToFactoryDefaults();
        _events.PowerCycleRequested();
    }

    private void SetGraphicsRendition(ReadOnlySpan<int> parameters)
    {
        int count = parameters.Length == 0 ? 1 : parameters.Length;
        for (int index = 0; index < count; index++)
        {
            int value = parameters.Length == 0 || parameters[index] < 0 ? 0 : parameters[index];
            _currentAttributes = value switch
            {
                0 => CellAttributes.None,
                1 => _currentAttributes | CellAttributes.Bold,
                4 => _currentAttributes | CellAttributes.Underline,
                5 => _currentAttributes | CellAttributes.Blink,
                7 => _currentAttributes | CellAttributes.Reverse,
                _ => _currentAttributes
            };
        }
    }

    private void SetMargins(ReadOnlySpan<int> parameters)
    {
        int top = Parameter(parameters, 0, 1);
        int bottom = Parameter(parameters, 1, ScreenModel.Rows);
        top = top == 0 ? 1 : top;
        bottom = bottom == 0 || bottom > ScreenModel.Rows ? ScreenModel.Rows : bottom;
        if (top >= bottom || top > ScreenModel.Rows) return;

        _topMargin = top - 1;
        _bottomMargin = bottom - 1;
        SetCursorPosition(1, 1);
        _pendingWrap = false;
    }

    private void SetPrivateModes(ReadOnlySpan<int> parameters, bool enabled)
    {
        for (int index = 0; index < parameters.Length; index++)
        {
            switch (parameters[index])
            {
                case 6:
                {
                    bool originChanged = _originMode != enabled;
                    _originMode = enabled;
                    SetCursorPosition(1, 1);
                    _pendingWrap = false;
                    if (originChanged) _events.ModeChanged();
                    break;
                }
                case 1: SetMode(ref _applicationCursorKeys, enabled); break;
                case 2:
                    if (!enabled) _vt52Graphics = false;
                    SetMode(ref _ansiMode, enabled);
                    break;
                case 3: SetColumnsMode(enabled ? 132 : 80); break;
                case 4: SetMode(ref _smoothScroll, enabled); break;
                case 5: SetMode(ref _reverseScreen, enabled); break;
                case 7:
                {
                    bool wrapChanged = _autoWrap != enabled;
                    _autoWrap = enabled;
                    if (!enabled) _pendingWrap = false;
                    if (wrapChanged) _events.ModeChanged();
                    break;
                }
                case 8: SetMode(ref _autoRepeat, enabled); break;
                case 9: SetMode(ref _interlace, enabled); break;
                case 18: SetMode(ref _printerFormFeed, enabled); break;
                case 19: SetMode(ref _printerExtent, enabled); break;
            }
        }
    }

    private void SetColumnsMode(int columns)
    {
        _screen.SetColumns(columns);
        _screen.FillRows(0, ScreenModel.Rows - 1, Cell.Blank, LineAttribute.SingleWidth);
        _topMargin = 0;
        _bottomMargin = ScreenModel.Rows - 1;
        _cursorRow = 0;
        _cursorColumn = 0;
        _pendingWrap = false;
        _events.ModeChanged();
    }

    private void SetMode(ref bool mode, bool enabled)
    {
        if (mode == enabled) return;
        mode = enabled;
        _events.ModeChanged();
    }

    private void SetNewLineMode(bool enabled)
    {
        bool changed = _newLineMode != enabled;
        _newLineMode = enabled;
        if (changed) _events.ModeChanged();
    }
}
