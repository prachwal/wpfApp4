namespace WpfApp4.Emu.Abstractions.Keyboard;

/// <summary>
/// Reusable PC AT -> machine keyboard matrix mapper supporting single keys, modifier combinations
/// (e.g. Shift+key, Ctrl+key, Commodore/Amiga Meta chords), reference-counted shared matrix cells,
/// and focus-loss release.
/// </summary>
public sealed class MatrixKeyboardMap
{
    private readonly int _rows;
    private readonly int _columns;
    private readonly int[,] _pressCounts;
    private readonly Dictionary<PcKey, MatrixKeyChord> _baseKeys = [];
    private readonly Dictionary<(PcKey Key, PcKeyModifiers Modifiers), MatrixKeyChord> _chords = [];
    private readonly Dictionary<PcKey, MatrixKeyChord> _activePressed = [];
    private readonly Action<int, int, bool>? _onCellChanged;

    public MatrixKeyboardMap(int rows, int columns, Action<int, int, bool>? onCellChanged = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        _rows = rows;
        _columns = columns;
        _pressCounts = new int[rows, columns];
        _onCellChanged = onCellChanged;
    }

    public int Rows => _rows;
    public int Columns => _columns;

    public MatrixKeyboardMap Map(PcKey key, int row, int column, MatrixKeyPosition? modifier = null)
    {
        ValidateCell(row, column);
        if (modifier is { } m)
        {
            ValidateCell(m.Row, m.Column);
        }
        _baseKeys[key] = new MatrixKeyChord(new MatrixKeyPosition(row, column), modifier);
        return this;
    }

    public MatrixKeyboardMap MapChord(PcKey key, PcKeyModifiers modifiers, int row, int column, MatrixKeyPosition? modifier = null)
    {
        ValidateCell(row, column);
        if (modifier is { } m)
        {
            ValidateCell(m.Row, m.Column);
        }
        _chords[(key, modifiers)] = new MatrixKeyChord(new MatrixKeyPosition(row, column), modifier);
        return this;
    }

    public bool IsPressed(int row, int column) =>
        (uint)row < (uint)_rows && (uint)column < (uint)_columns && _pressCounts[row, column] > 0;

    public MatrixKeyboardMap MapModifier(PcKeyModifiers modifiers, MatrixKeyPosition modifier, params PcKey[] keys)
    {
        ValidateCell(modifier.Row, modifier.Column);
        foreach (PcKey key in keys)
        {
            _chords[(key, modifiers)] = new MatrixKeyChord(_baseKeys[key].Primary, modifier);
        }
        return this;
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed)
    {
        if (key == PcKey.None)
        {
            return false;
        }

        if (!pressed)
        {
            if (!_activePressed.Remove(key, out MatrixKeyChord active))
            {
                return _chords.ContainsKey((key, modifiers)) || _baseKeys.ContainsKey(key);
            }

            AdjustCell(active.Primary, -1);
            if (active.Modifier is { } mod)
            {
                AdjustCell(mod, -1);
            }
            return true;
        }

        if (!_chords.TryGetValue((key, modifiers), out MatrixKeyChord chord)
            && !_baseKeys.TryGetValue(key, out chord))
        {
            return false;
        }

        if (_activePressed.TryGetValue(key, out MatrixKeyChord previous))
        {
            if (previous == chord)
            {
                return true;
            }
            AdjustCell(previous.Primary, -1);
            if (previous.Modifier is { } prevMod)
            {
                AdjustCell(prevMod, -1);
            }
        }

        _activePressed[key] = chord;
        AdjustCell(chord.Primary, +1);
        if (chord.Modifier is { } newMod)
        {
            AdjustCell(newMod, +1);
        }
        return true;
    }

    public bool SetKeyByName(string? keyName, bool pressed, PcKeyModifiers modifiers = PcKeyModifiers.None) =>
        PcKeyParser.TryParse(keyName, out PcKey key) && SetPcKey(key, modifiers, pressed);

    public void ReleaseAll()
    {
        if (_activePressed.Count == 0)
        {
            return;
        }

        foreach (MatrixKeyChord chord in _activePressed.Values)
        {
            AdjustCell(chord.Primary, -1);
            if (chord.Modifier is { } mod)
            {
                AdjustCell(mod, -1);
            }
        }
        _activePressed.Clear();
    }

    private void AdjustCell(MatrixKeyPosition pos, int delta)
    {
        int prev = _pressCounts[pos.Row, pos.Column];
        int next = Math.Max(0, prev + delta);
        _pressCounts[pos.Row, pos.Column] = next;
        bool wasDown = prev > 0;
        bool isDown = next > 0;
        if (wasDown != isDown)
        {
            _onCellChanged?.Invoke(pos.Row, pos.Column, isDown);
        }
    }

    private void ValidateCell(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, _rows);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, _columns);
    }
}
