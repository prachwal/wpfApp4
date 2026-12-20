using WpfApp4.Emu.Abstractions.Keyboard;

namespace WpfApp4.Emu.Machines.CoCo;

/// <summary>
/// Maps PC AT keyboard events (<see cref="PcKey"/> + <see cref="PcKeyModifiers"/>)
/// onto the 7x8 TRS-80 Color Computer / Dragon 32 keyboard matrix.
/// </summary>
public sealed class CoCoKeyboardMapper
{
    private static readonly (PcKey Key, PcKeyModifiers Modifiers)[] SuppressHostShiftChords =
    [
        (PcKey.D2, PcKeyModifiers.Shift),           // PC '@' -> CoCo '@' (unshifted)
        (PcKey.OemSemicolon, PcKeyModifiers.Shift), // PC ':' -> CoCo ':' (unshifted)
    ];

    private readonly CoCoKey?[,] _matrix;
    private readonly Action<CoCoKey, bool> _setKey;
    private readonly Action _clearKeys;
    private readonly MatrixKeyboardMap _map;
    private readonly HashSet<PcKey> _pressedHostKeys = [];
    private readonly HashSet<PcKey> _suppressedShiftHolders = [];
    private readonly MatrixKeyPosition _shiftPosition;

    public CoCoKeyboardMapper(CoCoKey?[,] matrix, Action<CoCoKey, bool> setKey, Action clearKeys)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(setKey);
        ArgumentNullException.ThrowIfNull(clearKeys);

        _matrix = matrix;
        _setKey = setKey;
        _clearKeys = clearKeys;
        _shiftPosition = FindPosition(CoCoKey.Shift);
        _map = BuildMap();
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed)
    {
        if (key == PcKey.None)
        {
            return false;
        }

        if (key is PcKey.LeftShift or PcKey.RightShift)
        {
            key = PcKey.LeftShift;
            if (pressed)
            {
                _pressedHostKeys.Add(key);
                if (_suppressedShiftHolders.Count == 0)
                {
                    _setKey(CoCoKey.Shift, true);
                }
            }
            else
            {
                _pressedHostKeys.Remove(key);
                if (_suppressedShiftHolders.Count == 0)
                {
                    _setKey(CoCoKey.Shift, false);
                }
            }
            return true;
        }

        if (pressed)
        {
            if (!_pressedHostKeys.Add(key))
            {
                return true;
            }

            if (ShouldSuppressHostShift(key, modifiers) && _suppressedShiftHolders.Add(key))
            {
                _setKey(CoCoKey.Shift, false);
            }

            bool handled = _map.SetPcKey(key, modifiers, true);
            if (!handled && _suppressedShiftHolders.Remove(key) && _suppressedShiftHolders.Count == 0 && _pressedHostKeys.Contains(PcKey.LeftShift))
            {
                _setKey(CoCoKey.Shift, true);
            }
            return handled;
        }
        else
        {
            bool wasPressed = _pressedHostKeys.Remove(key);
            bool handled = _map.SetPcKey(key, modifiers, false);
            if (_suppressedShiftHolders.Remove(key) && _suppressedShiftHolders.Count == 0 && _pressedHostKeys.Contains(PcKey.LeftShift))
            {
                _setKey(CoCoKey.Shift, true);
            }
            return wasPressed || handled;
        }
    }

    public void ReleaseAll()
    {
        _map.ReleaseAll();
        _pressedHostKeys.Clear();
        _suppressedShiftHolders.Clear();
        _clearKeys();
    }

    private MatrixKeyboardMap BuildMap()
    {
        MatrixKeyboardMap map = new(7, 8, (row, column, pressed) =>
        {
            if (_matrix[row, column] is { } mappedKey)
            {
                _setKey(mappedKey, pressed);
            }
        });

        for (int i = 0; i < 26; i++)
        {
            MapDirect(map, PcKey.A + i, CoCoKey.A + i);
        }

        for (int i = 0; i < 10; i++)
        {
            MapDirect(map, PcKey.D0 + i, CoCoKey.D0 + i);
            MapDirect(map, PcKey.NumPad0 + i, CoCoKey.D0 + i);
        }

        // PC shifted digits that differ from CoCo's Shift+digit legends
        MapChordUnshifted(map, PcKey.D2, CoCoKey.At);             // '@' -> CoCo '@' (unshifted)
        MapChordWithShift(map, PcKey.D7, CoCoKey.D6);             // '&' -> CoCo Shift+6
        MapChordWithShift(map, PcKey.D8, CoCoKey.Colon);          // '*' -> CoCo Shift+:
        MapChordWithShift(map, PcKey.D9, CoCoKey.D8);             // '(' -> CoCo Shift+8
        MapChordWithShift(map, PcKey.D0, CoCoKey.D9);             // ')' -> CoCo Shift+9

        MapDirect(map, PcKey.Space, CoCoKey.Space);
        MapDirect(map, PcKey.Enter, CoCoKey.Enter);
        MapDirect(map, PcKey.Backspace, CoCoKey.Left);
        MapDirect(map, PcKey.Delete, CoCoKey.Left);
        MapDirect(map, PcKey.Left, CoCoKey.Left);
        MapDirect(map, PcKey.Right, CoCoKey.Right);
        MapDirect(map, PcKey.Up, CoCoKey.Up);
        MapDirect(map, PcKey.Down, CoCoKey.Down);
        MapDirect(map, PcKey.Escape, CoCoKey.Break);
        MapDirect(map, PcKey.Pause, CoCoKey.Break);
        MapDirect(map, PcKey.Home, CoCoKey.Clear);
        MapDirect(map, PcKey.LeftAlt, CoCoKey.Break);
        MapDirect(map, PcKey.LeftMeta, CoCoKey.Clear);

        // Punctuation & symbols matching US/PL PC AT legends
        MapDirect(map, PcKey.OemSemicolon, CoCoKey.Semicolon);     // ';'
        MapChordUnshifted(map, PcKey.OemSemicolon, CoCoKey.Colon); // ':' (host Shift suppressed)

        MatrixKeyPosition minusPos = FindPosition(CoCoKey.Minus);
        MatrixKeyPosition semiPos = FindPosition(CoCoKey.Semicolon);
        map.Map(PcKey.OemPlus, minusPos.Row, minusPos.Column, _shiftPosition); // '=' -> CoCo Shift+-
        map.MapChord(PcKey.OemPlus, PcKeyModifiers.Shift, semiPos.Row, semiPos.Column, _shiftPosition); // '+' -> CoCo Shift+;

        MatrixKeyPosition d7Pos = FindPosition(CoCoKey.D7);
        MatrixKeyPosition d2Pos = FindPosition(CoCoKey.D2);
        map.Map(PcKey.OemQuotes, d7Pos.Row, d7Pos.Column, _shiftPosition); // '\'' -> CoCo Shift+7
        map.MapChord(PcKey.OemQuotes, PcKeyModifiers.Shift, d2Pos.Row, d2Pos.Column, _shiftPosition); // '"' -> CoCo Shift+2

        MapDirect(map, PcKey.OemComma, CoCoKey.Comma);
        MapDirect(map, PcKey.OemMinus, CoCoKey.Minus);
        MapDirect(map, PcKey.OemPeriod, CoCoKey.Period);
        MapDirect(map, PcKey.OemQuestion, CoCoKey.Slash);

        return map;
    }

    private void MapDirect(MatrixKeyboardMap map, PcKey pcKey, CoCoKey cocoKey)
    {
        MatrixKeyPosition pos = FindPosition(cocoKey);
        map.Map(pcKey, pos.Row, pos.Column);
        map.MapChord(pcKey, PcKeyModifiers.Shift, pos.Row, pos.Column, _shiftPosition);
    }

    private void MapChordWithShift(MatrixKeyboardMap map, PcKey pcKey, CoCoKey cocoKey)
    {
        MatrixKeyPosition pos = FindPosition(cocoKey);
        map.MapChord(pcKey, PcKeyModifiers.Shift, pos.Row, pos.Column, _shiftPosition);
    }

    private void MapChordUnshifted(MatrixKeyboardMap map, PcKey pcKey, CoCoKey cocoKey)
    {
        MatrixKeyPosition pos = FindPosition(cocoKey);
        map.MapChord(pcKey, PcKeyModifiers.Shift, pos.Row, pos.Column);
    }

    private static bool ShouldSuppressHostShift(PcKey key, PcKeyModifiers modifiers)
    {
        foreach ((PcKey k, PcKeyModifiers m) in SuppressHostShiftChords)
        {
            if (k == key && (modifiers & m) == m)
            {
                return true;
            }
        }
        return false;
    }

    private MatrixKeyPosition FindPosition(CoCoKey key)
    {
        for (int row = 0; row < _matrix.GetLength(0); row++)
        {
            for (int column = 0; column < _matrix.GetLength(1); column++)
            {
                if (_matrix[row, column] == key)
                {
                    return new MatrixKeyPosition(row, column);
                }
            }
        }

        throw new InvalidOperationException($"CoCo key {key} is not in the keyboard matrix.");
    }
}
