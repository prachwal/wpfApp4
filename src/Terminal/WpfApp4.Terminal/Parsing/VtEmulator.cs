using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.SetUp;

namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator : IVtSink
{
    private readonly ScreenModel _screen;
    private readonly IEmulatorEvents _events;
    private TerminalSettings _settings;
    private readonly bool[] _tabStops = new bool[ScreenModel.MaxColumns];
    private int _cursorRow;
    private int _cursorColumn;
    private int _topMargin;
    private int _bottomMargin = ScreenModel.Rows - 1;
    private CellAttributes _currentAttributes;
    private bool _pendingWrap;
    private bool _autoWrap;
    private bool _originMode;
    private bool _newLineMode;
    private bool _applicationCursorKeys;
    private bool _ansiMode = true;
    private bool _smoothScroll;
    private bool _reverseScreen;
    private bool _autoRepeat = true;
    private bool _interlace;
    private bool _printerFormFeed;
    private bool _printerExtent;
    private bool _keypadApplication;
    private bool _vt52Graphics;
    private CharSet _g0 = CharSet.UsAscii;
    private CharSet _g1 = CharSet.UsAscii;
    private bool _g0ExplicitlyDesignated;
    private bool _g1ExplicitlyDesignated;
    private bool _useG1;
    private CursorSnapshot _savedCursor;
    private bool _hasSavedCursor;
    private bool _led1;
    private bool _led2;
    private bool _led3;
    private bool _led4;

    internal VtEmulator(ScreenModel screen, IEmulatorEvents events, TerminalSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(events);
        _screen = screen;
        _events = events;
        _settings = settings ?? TerminalSettings.FactoryDefaults;
        _screen.SetColumns(_settings.Columns);
        InitializeStateFromSettings();
    }

    internal ScreenModel Screen => _screen;
    internal int CursorRow => _cursorRow;
    internal int CursorColumn => _cursorColumn;
    internal int TopMargin => _topMargin;
    internal int BottomMargin => _bottomMargin;
    internal bool PendingWrap => _pendingWrap;
    internal bool AutoWrap => _autoWrap;
    internal bool OriginMode => _originMode;
    internal bool NewLineMode => _newLineMode;
    internal bool ApplicationCursorKeys => _applicationCursorKeys;
    internal bool AnsiMode => _ansiMode;
    internal bool SmoothScroll => _smoothScroll;
    internal bool ReverseScreen => _reverseScreen;
    internal bool AutoRepeat => _autoRepeat;
    internal bool Interlace => _interlace;
    internal bool PrinterFormFeed => _printerFormFeed;
    internal bool PrinterExtent => _printerExtent;
    internal bool KeypadApplication => _keypadApplication;
    internal CharSet G0 => _g0;
    internal CharSet G1 => _g1;
    internal bool IsG1Active => _useG1;
    internal bool Vt52Graphics => _vt52Graphics;
    internal CellAttributes CurrentAttributes => _currentAttributes;
    internal ReadOnlySpan<bool> TabStops => _tabStops;
    internal bool IsTabStop(int column) => (uint)column < _tabStops.Length && _tabStops[column];
    internal bool Led1 => _led1;
    internal bool Led2 => _led2;
    internal bool Led3 => _led3;
    internal bool Led4 => _led4;
    internal CursorStyle CursorStyle => _settings.CursorStyle;
    internal TerminalSettings CurrentSettings => _settings with
    {
        Columns = _screen.Columns,
        TabStops = System.Collections.Immutable.ImmutableArray.CreateRange(_tabStops),
        SmoothScroll = _smoothScroll,
        AutoRepeat = _autoRepeat,
        ReverseScreen = _reverseScreen,
        AnsiMode = _ansiMode,
        Wrap = _autoWrap,
        NewLine = _newLineMode,
        Interlace = _interlace
    };

    public bool IsVt52Mode => !_ansiMode;

    public void EscDispatch(ReadOnlySpan<byte> intermediates, byte final)
    {
        if (intermediates.Length == 1 && intermediates[0] == (byte)'#')
        {
            DispatchLineAttribute(final);
            return;
        }

        if (intermediates.Length == 1 && intermediates[0] is (byte)'(' or (byte)')')
        {
            DesignateCharacterSet(intermediates[0] == (byte)'(', final);
            return;
        }

        if (intermediates.Length != 0)
        {
            return;
        }

        switch (final)
        {
            case (byte)'D':
                Index();
                break;
            case (byte)'E':
                _cursorColumn = 0;
                Index();
                break;
            case (byte)'H':
                _tabStops[_cursorColumn] = true;
                break;
            case (byte)'M':
                ReverseIndex();
                break;
            case (byte)'7': SaveCursor(); break;
            case (byte)'8': RestoreCursor(); break;
            case (byte)'=': SetMode(ref _keypadApplication, true); break;
            case (byte)'>': SetMode(ref _keypadApplication, false); break;
            case (byte)'Z': SendDeviceAttributes(); break;
            case (byte)'c':
                ResetToFactoryDefaults();
                _events.PowerCycleRequested();
                break;
        }
    }

    public void CsiDispatch(ReadOnlySpan<int> parameters, ReadOnlySpan<byte> intermediates, byte final, bool privateMarker)
    {
        if (intermediates.Length != 0)
        {
            return;
        }

        if (privateMarker)
        {
            if (final is (byte)'h' or (byte)'l')
            {
                SetPrivateModes(parameters, final == (byte)'h');
            }
            else if (final == (byte)'n')
            {
                DispatchPrivateStatus(parameters);
            }

            return;
        }

        switch (final)
        {
            case (byte)'A':
                MoveVertical(-MovementParameter(parameters, 0));
                break;
            case (byte)'B':
                MoveVertical(MovementParameter(parameters, 0));
                break;
            case (byte)'C':
                MoveHorizontal(MovementParameter(parameters, 0));
                break;
            case (byte)'D':
                MoveHorizontal(-MovementParameter(parameters, 0));
                break;
            case (byte)'H':
            case (byte)'f':
                SetCursorPosition(Parameter(parameters, 0, 1), Parameter(parameters, 1, 1));
                break;
            case (byte)'J':
                EraseDisplay(Parameter(parameters, 0, 0));
                break;
            case (byte)'K':
                EraseLine(Parameter(parameters, 0, 0));
                break;
            case (byte)'g':
                ClearTabStops(Parameter(parameters, 0, 0));
                break;
            case (byte)'m':
                SetGraphicsRendition(parameters);
                break;
            case (byte)'r':
                SetMargins(parameters);
                break;
            case (byte)'n':
                DispatchStatus(parameters);
                break;
            case (byte)'c':
                if (Parameter(parameters, 0, 0) == 0) SendDeviceAttributes();
                break;
            case (byte)'x':
                DispatchRequestParameters(parameters);
                break;
            case (byte)'q':
                DispatchLeds(parameters);
                break;
            case (byte)'y':
                DispatchDeviceTest(parameters);
                break;
            case (byte)'h':
            case (byte)'l':
                for (int index = 0; index < parameters.Length; index++)
                {
                    if (parameters[index] == 20) SetNewLineMode(final == (byte)'h');
                }
                break;
        }
    }

    internal void ApplySettings(TerminalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var oldBase = BaseCharacterSet;
        var columnsChanged = _screen.Columns != settings.Columns;
        _settings = settings;

        if (columnsChanged)
        {
            _screen.SetColumns(settings.Columns);
            _screen.FillRows(0, ScreenModel.Rows - 1, Cell.Blank, LineAttribute.SingleWidth);
            _topMargin = 0;
            _bottomMargin = ScreenModel.Rows - 1;
            _cursorRow = 0;
            _cursorColumn = 0;
            _pendingWrap = false;
        }

        var newBase = BaseCharacterSet;
        if (oldBase != newBase)
        {
            if (!_g0ExplicitlyDesignated) _g0 = newBase;
            if (!_g1ExplicitlyDesignated) _g1 = newBase;
        }

        settings.TabStops.AsSpan().CopyTo(_tabStops);
        _smoothScroll = settings.SmoothScroll;
        _reverseScreen = settings.ReverseScreen;
        _autoRepeat = settings.AutoRepeat;
        _ansiMode = settings.AnsiMode;
        if (!_ansiMode) _vt52Graphics = false;
        if (_autoWrap && !settings.Wrap) _pendingWrap = false;
        _autoWrap = settings.Wrap;
        _newLineMode = settings.NewLine;
        _interlace = settings.Interlace;
        _events.ModeChanged();
    }

    private int LastColumn(int row) => (_screen.GetLineAttribute(row) == LineAttribute.SingleWidth ? _screen.Columns : _screen.Columns / 2) - 1;

    private static int Parameter(ReadOnlySpan<int> parameters, int index, int defaultValue)
    {
        if ((uint)index >= (uint)parameters.Length || parameters[index] < 0) return defaultValue;
        return parameters[index];
    }

    private static int MovementParameter(ReadOnlySpan<int> parameters, int index)
    {
        int value = Parameter(parameters, index, 1);
        return value == 0 ? 1 : value;
    }

    private readonly record struct CursorSnapshot(int Row, int Column, CellAttributes Attributes, CharSet G0, CharSet G1, bool UseG1, bool OriginMode, bool PendingWrap, bool G0ExplicitlyDesignated, bool G1ExplicitlyDesignated);

}
