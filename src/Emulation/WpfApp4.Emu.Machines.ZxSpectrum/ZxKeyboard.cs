using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// ZX Spectrum 8x5 keyboard matrix mapper and zero-allocation auto-typer with CAPS SHIFT and SYMBOL SHIFT support.
/// </summary>
public sealed class ZxKeyboard : IDevice
{
    // About 2 frames down and 5 frames up. The ROM tracks keys in two KSTATE slots that stay busy for a few
    // frames after release; with a shorter gap it drops characters and merges double letters. Measured with
    // the original 48K and 128K ROMs: gaps of 3 frames or less lose input, 4 or more do not.
    public const long KeyHoldTStates = 142_000;
    public const long KeyReleaseTStates = 355_000;

    private const int CapsShiftRow = 0;
    private const int CapsShiftCol = 0;
    private const int SymbolShiftRow = 7;
    private const int SymbolShiftCol = 1;

    private readonly record struct KeyStroke(byte Row, byte Col, bool CapsShift, bool SymbolShift);

    private readonly ZxUla _ula;
    private readonly Lock _gate = new();
    private readonly byte[] _heldRows = new byte[8];
    private readonly byte[] _typedRows = new byte[8];
    private readonly Queue<KeyStroke> _queue = new(64);
    private long _remainingTStates;
    private bool _holding;
    private volatile bool _hasPendingWork;

    public ZxKeyboard(ZxUla ula)
    {
        ArgumentNullException.ThrowIfNull(ula);
        _ula = ula;
    }

    public string Name => "ZX Keyboard";

    public bool IsTyping => _hasPendingWork;

    public void SetKey(int row, int col, bool pressed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, 8);
        ArgumentOutOfRangeException.ThrowIfNegative(col);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(col, 5);

        lock (_gate)
        {
            byte mask = (byte)(1 << col);
            if (pressed)
            {
                _heldRows[row] |= mask;
            }
            else
            {
                _heldRows[row] &= (byte)~mask;
            }

            SyncRow(row);
        }
    }

    public bool TrySetKey(string keyName, bool pressed)
    {
        if (!TryMapKeyName(keyName, out int row, out int col))
        {
            return false;
        }

        SetKey(row, col, pressed);
        return true;
    }

    public void TypeAscii(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return;
        }

        lock (_gate)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                if (TryMapChar(ch, out int row, out int col, out bool capsShift, out bool symbolShift))
                {
                    _queue.Enqueue(new KeyStroke((byte)row, (byte)col, capsShift, symbolShift));
                }
            }

            if (!_holding && _remainingTStates == 0 && _queue.TryDequeue(out var first))
            {
                PressTypedKey(first);
                _holding = true;
                _remainingTStates = KeyHoldTStates;
            }

            _hasPendingWork = _holding || _remainingTStates > 0 || _queue.Count > 0;
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (!_hasPendingWork || cycles == 0)
        {
            return;
        }

        lock (_gate)
        {
            long remaining = cycles;
            while (remaining > 0)
            {
                if (_holding)
                {
                    if (remaining < _remainingTStates)
                    {
                        _remainingTStates -= remaining;
                        return;
                    }

                    remaining -= _remainingTStates;
                    ClearTypedKeys();
                    _holding = false;
                    _remainingTStates = KeyReleaseTStates;
                    continue;
                }

                if (_remainingTStates > 0)
                {
                    if (remaining < _remainingTStates)
                    {
                        _remainingTStates -= remaining;
                        return;
                    }

                    remaining -= _remainingTStates;
                    _remainingTStates = 0;
                }

                if (_queue.TryDequeue(out var next))
                {
                    PressTypedKey(next);
                    _holding = true;
                    _remainingTStates = KeyHoldTStates;
                }
                else
                {
                    _hasPendingWork = false;
                    return;
                }
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_heldRows);
            Array.Clear(_typedRows);
            _queue.Clear();
            _holding = false;
            _remainingTStates = 0;
            _hasPendingWork = false;
            _ula.ClearKeys();
        }
    }

    public static bool TryMapKeyName(string keyName, out int row, out int col)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            row = 0;
            col = 0;
            return false;
        }

        switch (keyName.ToUpperInvariant())
        {
            case "CAPS":
            case "CAPS_SHIFT":
            case "CAPSSHIFT":
            case "SHIFT":
                row = 0; col = 0; return true;
            case "Z": row = 0; col = 1; return true;
            case "X": row = 0; col = 2; return true;
            case "C": row = 0; col = 3; return true;
            case "V": row = 0; col = 4; return true;

            case "A": row = 1; col = 0; return true;
            case "S": row = 1; col = 1; return true;
            case "D": row = 1; col = 2; return true;
            case "F": row = 1; col = 3; return true;
            case "G": row = 1; col = 4; return true;

            case "Q": row = 2; col = 0; return true;
            case "W": row = 2; col = 1; return true;
            case "E": row = 2; col = 2; return true;
            case "R": row = 2; col = 3; return true;
            case "T": row = 2; col = 4; return true;

            case "1": row = 3; col = 0; return true;
            case "2": row = 3; col = 1; return true;
            case "3": row = 3; col = 2; return true;
            case "4": row = 3; col = 3; return true;
            case "5": row = 3; col = 4; return true;

            case "0": row = 4; col = 0; return true;
            case "9": row = 4; col = 1; return true;
            case "8": row = 4; col = 2; return true;
            case "7": row = 4; col = 3; return true;
            case "6": row = 4; col = 4; return true;

            case "P": row = 5; col = 0; return true;
            case "O": row = 5; col = 1; return true;
            case "I": row = 5; col = 2; return true;
            case "U": row = 5; col = 3; return true;
            case "Y": row = 5; col = 4; return true;

            case "ENTER":
            case "RETURN":
                row = 6; col = 0; return true;
            case "L": row = 6; col = 1; return true;
            case "K": row = 6; col = 2; return true;
            case "J": row = 6; col = 3; return true;
            case "H": row = 6; col = 4; return true;

            case "SPACE":
                row = 7; col = 0; return true;
            case "SYM":
            case "SYMBOL":
            case "SYMBOL_SHIFT":
            case "SYMBOLSHIFT":
            case "CTRL":
                row = 7; col = 1; return true;
            case "M": row = 7; col = 2; return true;
            case "N": row = 7; col = 3; return true;
            case "B": row = 7; col = 4; return true;

            default:
                row = 0;
                col = 0;
                return false;
        }
    }

    public static bool TryMapChar(char ch, out int row, out int col, out bool capsShift, out bool symbolShift)
    {
        capsShift = false;
        symbolShift = false;

        if (ch is >= 'a' and <= 'z')
        {
            return TryMapLetter(ch, out row, out col);
        }

        if (ch is >= 'A' and <= 'Z')
        {
            capsShift = true;
            return TryMapLetter((char)(ch + ('a' - 'A')), out row, out col);
        }

        switch (ch)
        {
            case '1': row = 3; col = 0; return true;
            case '2': row = 3; col = 1; return true;
            case '3': row = 3; col = 2; return true;
            case '4': row = 3; col = 3; return true;
            case '5': row = 3; col = 4; return true;
            case '6': row = 4; col = 4; return true;
            case '7': row = 4; col = 3; return true;
            case '8': row = 4; col = 2; return true;
            case '9': row = 4; col = 1; return true;
            case '0': row = 4; col = 0; return true;

            case '\r':
            case '\n':
                row = 6; col = 0; return true;
            case ' ':
                row = 7; col = 0; return true;
            case '\b':
            case '\u007F':
                capsShift = true;
                row = 4; col = 0; return true;

            case '!': symbolShift = true; row = 3; col = 0; return true;
            case '@': symbolShift = true; row = 3; col = 1; return true;
            case '#': symbolShift = true; row = 3; col = 2; return true;
            case '$': symbolShift = true; row = 3; col = 3; return true;
            case '%': symbolShift = true; row = 3; col = 4; return true;
            case '&': symbolShift = true; row = 4; col = 4; return true;
            case '\'': symbolShift = true; row = 4; col = 3; return true;
            case '(': symbolShift = true; row = 4; col = 2; return true;
            case ')': symbolShift = true; row = 4; col = 1; return true;
            case '_': symbolShift = true; row = 4; col = 0; return true;

            case '<': symbolShift = true; row = 2; col = 3; return true;
            case '>': symbolShift = true; row = 2; col = 4; return true;
            case ';': symbolShift = true; row = 5; col = 1; return true;
            case '"': symbolShift = true; row = 5; col = 0; return true;
            case '^': symbolShift = true; row = 6; col = 4; return true;
            case '-': symbolShift = true; row = 6; col = 3; return true;
            case '+': symbolShift = true; row = 6; col = 2; return true;
            case '=': symbolShift = true; row = 6; col = 1; return true;
            case ':': symbolShift = true; row = 0; col = 1; return true;
            case '£': symbolShift = true; row = 0; col = 2; return true;
            case '?': symbolShift = true; row = 0; col = 3; return true;
            case '/': symbolShift = true; row = 0; col = 4; return true;
            case '*': symbolShift = true; row = 7; col = 4; return true;
            case ',': symbolShift = true; row = 7; col = 3; return true;
            case '.': symbolShift = true; row = 7; col = 2; return true;

            default:
                row = 0;
                col = 0;
                return false;
        }
    }

    private static bool TryMapLetter(char lower, out int row, out int col)
    {
        switch (lower)
        {
            case 'z': row = 0; col = 1; return true;
            case 'x': row = 0; col = 2; return true;
            case 'c': row = 0; col = 3; return true;
            case 'v': row = 0; col = 4; return true;

            case 'a': row = 1; col = 0; return true;
            case 's': row = 1; col = 1; return true;
            case 'd': row = 1; col = 2; return true;
            case 'f': row = 1; col = 3; return true;
            case 'g': row = 1; col = 4; return true;

            case 'q': row = 2; col = 0; return true;
            case 'w': row = 2; col = 1; return true;
            case 'e': row = 2; col = 2; return true;
            case 'r': row = 2; col = 3; return true;
            case 't': row = 2; col = 4; return true;

            case 'p': row = 5; col = 0; return true;
            case 'o': row = 5; col = 1; return true;
            case 'i': row = 5; col = 2; return true;
            case 'u': row = 5; col = 3; return true;
            case 'y': row = 5; col = 4; return true;

            case 'l': row = 6; col = 1; return true;
            case 'k': row = 6; col = 2; return true;
            case 'j': row = 6; col = 3; return true;
            case 'h': row = 6; col = 4; return true;

            case 'm': row = 7; col = 2; return true;
            case 'n': row = 7; col = 3; return true;
            case 'b': row = 7; col = 4; return true;

            default:
                row = 0;
                col = 0;
                return false;
        }
    }

    private void PressTypedKey(KeyStroke stroke)
    {
        _typedRows[stroke.Row] |= (byte)(1 << stroke.Col);
        SyncRow(stroke.Row);

        if (stroke.CapsShift)
        {
            _typedRows[CapsShiftRow] |= 1 << CapsShiftCol;
            SyncRow(CapsShiftRow);
        }

        if (stroke.SymbolShift)
        {
            _typedRows[SymbolShiftRow] |= 1 << SymbolShiftCol;
            SyncRow(SymbolShiftRow);
        }
    }

    private void ClearTypedKeys()
    {
        for (int row = 0; row < 8; row++)
        {
            if (_typedRows[row] != 0)
            {
                _typedRows[row] = 0;
                SyncRow(row);
            }
        }
    }

    private void SyncRow(int row)
    {
        int combined = _heldRows[row] | _typedRows[row];
        for (int col = 0; col < 5; col++)
        {
            _ula.SetKey(row, col, (combined & (1 << col)) != 0);
        }
    }
}
