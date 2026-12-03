using System.Collections.Immutable;
using WpfApp4.Terminal.Screen;

namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator
{
    private static readonly char[] DecSpecialGraphics =
    [
        ' ', '◆', '▒', '␉', '␌', '␍', '␊', '°', '±', '␤', '␋', '┘', '┐', '┌', '└', '┼',
        '⎺', '⎻', '─', '⎼', '⎽', '├', '┤', '┴', '┬', '│', '≤', '≥', 'π', '≠', '£', '·'
    ];

    /// <summary>The Unicode character a cell shows, with the DEC special graphics and UK sets applied.</summary>
    internal static char DisplayChar(Cell cell)
    {
        if (cell.Set == CharSet.DecSpecialGraphics && cell.Code is >= 0x5F and <= 0x7E)
        {
            return DecSpecialGraphics[cell.Code - 0x5F];
        }

        if (cell.Set == CharSet.Uk && cell.Code == (byte)'#')
        {
            return '£';
        }

        return (char)cell.Code;
    }

    private void DesignateCharacterSet(bool g0, byte final)
    {
        CharSet? characterSet = final switch
        {
            (byte)'A' => CharSet.Uk,
            (byte)'B' => CharSet.UsAscii,
            (byte)'0' or (byte)'2' => CharSet.DecSpecialGraphics,
            (byte)'1' => CharSet.UsAscii,
            _ => null
        };

        if (characterSet is not { } value) return;
        if (g0)
        {
            _g0 = value;
            _g0ExplicitlyDesignated = true;
        }
        else
        {
            _g1 = value;
            _g1ExplicitlyDesignated = true;
        }
    }

    private void DispatchLineAttribute(byte final)
    {
        switch (final)
        {
            case (byte)'3': SetCurrentLineAttribute(LineAttribute.DoubleHeightTop); break;
            case (byte)'4': SetCurrentLineAttribute(LineAttribute.DoubleHeightBottom); break;
            case (byte)'5': SetCurrentLineAttribute(LineAttribute.SingleWidth); break;
            case (byte)'6': SetCurrentLineAttribute(LineAttribute.DoubleWidth); break;
            case (byte)'8': AlignmentTest(); break;
        }
    }

    private void SetCurrentLineAttribute(LineAttribute attribute)
    {
        LineAttribute previous = _screen.GetLineAttribute(_cursorRow);
        _screen.SetLineAttribute(_cursorRow, attribute);
        if (previous == LineAttribute.SingleWidth && attribute != LineAttribute.SingleWidth)
        {
            _screen.Fill(_cursorRow, _screen.Columns / 2, _screen.Columns - 1, Cell.Blank);
        }

        ClampCursorColumn();
        _pendingWrap = false;
    }

    private void AlignmentTest()
    {
        _screen.FillRows(0, ScreenModel.Rows - 1, new Cell((byte)'E', CharSet.UsAscii, CellAttributes.None), LineAttribute.SingleWidth);
        _topMargin = 0;
        _bottomMargin = ScreenModel.Rows - 1;
        _cursorRow = 0;
        _cursorColumn = 0;
        _pendingWrap = false;
    }

    private void SaveCursor()
    {
        _savedCursor = new CursorSnapshot(_cursorRow, _cursorColumn, _currentAttributes, _g0, _g1, _useG1, _originMode, _pendingWrap, _g0ExplicitlyDesignated, _g1ExplicitlyDesignated);
        _hasSavedCursor = true;
    }

    private void RestoreCursor()
    {
        if (!_hasSavedCursor)
        {
            _cursorRow = 0;
            _cursorColumn = 0;
            _currentAttributes = CellAttributes.None;
            _g0 = _g1 = BaseCharacterSet;
            _g0ExplicitlyDesignated = _g1ExplicitlyDesignated = false;
            _useG1 = false;
            _originMode = false;
            _pendingWrap = false;
            return;
        }

        _cursorRow = Math.Clamp(_savedCursor.Row, 0, ScreenModel.Rows - 1);
        int lastColumn = LastColumn(_cursorRow);
        bool columnWasTruncated = _savedCursor.Column > lastColumn;
        _cursorColumn = Math.Min(_savedCursor.Column, lastColumn);
        _currentAttributes = _savedCursor.Attributes;
        _g0 = _savedCursor.G0;
        _g1 = _savedCursor.G1;
        _g0ExplicitlyDesignated = _savedCursor.G0ExplicitlyDesignated;
        _g1ExplicitlyDesignated = _savedCursor.G1ExplicitlyDesignated;
        _useG1 = _savedCursor.UseG1;
        _originMode = _savedCursor.OriginMode;
        _pendingWrap = _savedCursor.PendingWrap && !columnWasTruncated;
    }

    internal static char MapCharacter(CharSet characterSet, byte code)
    {
        if (code == 0x20) return ' ';
        return characterSet switch
        {
            CharSet.Uk when code == 0x23 => '£',
            CharSet.DecSpecialGraphics when code is >= 0x5F and <= 0x7E => DecSpecialGraphics[code - 0x5F],
            _ => (char)code
        };
    }

    private CharSet BaseCharacterSet => _settings.UseUkCharset ? CharSet.Uk : CharSet.UsAscii;

    private void ResetToFactoryDefaults()
    {
        _screen.SetColumns(_settings.Columns);
        _screen.FillRows(0, ScreenModel.Rows - 1, Cell.Blank, LineAttribute.SingleWidth);
        InitializeStateFromSettings();
        _led1 = _led2 = _led3 = _led4 = false;
        _events.ModeChanged();
    }

    private void InitializeStateFromSettings()
    {
        _cursorRow = 0;
        _cursorColumn = 0;
        _topMargin = 0;
        _bottomMargin = ScreenModel.Rows - 1;
        _currentAttributes = CellAttributes.None;
        _pendingWrap = false;
        _autoWrap = _settings.Wrap;
        _originMode = false;
        _newLineMode = _settings.NewLine;
        _applicationCursorKeys = false;
        _ansiMode = _settings.AnsiMode;
        _smoothScroll = _settings.SmoothScroll;
        _reverseScreen = _settings.ReverseScreen;
        _autoRepeat = _settings.AutoRepeat;
        _interlace = _settings.Interlace;
        _printerFormFeed = false;
        _printerExtent = false;
        _keypadApplication = false;
        _vt52Graphics = false;
        _unsolicitedReportsEnabled = false;
        _g0 = _g1 = BaseCharacterSet;
        _g0ExplicitlyDesignated = _g1ExplicitlyDesignated = false;
        _useG1 = false;
        _hasSavedCursor = false;
        _settings.TabStops.AsSpan().CopyTo(_tabStops);
    }
}
