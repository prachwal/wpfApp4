using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>
/// The Model I keyboard matrix, memory mapped at $3800-$3BFF: address bits A0-A7 select rows, the data bits are the
/// keys. Typed characters are pressed one at a time long enough for the ROM to scan them. The matrix follows
/// https://www.trs-80.com/main-internal-keyboard-map.htm. The left arrow is the Level II backspace key; CLEAR
/// (typed here as a form feed) clears the screen. Not thread safe: the host serialises access.
/// </summary>
public sealed class Trs80Keyboard : IMemoryMapped
{
    public const int Capacity = 4096;
    public const char ArrowLeft = '←';
    public const char ArrowUp = '↑';
    public const char ArrowRight = '→';
    public const char ArrowDown = '↓';

    private const long PressCycles = 100_000;
    private const long ReleaseCycles = 50_000;

    // After Return the ROM runs the command and prints READY. A key pressed at the normal pace is missed then
    // (measured with Level II 1.3), so the next queued key waits longer, as a person typing would.
    private const long ReturnReleaseCycles = 150_000;
    private const int ShiftRow = 7;

    private readonly byte[] _rows = new byte[8];
    private readonly Queue<char> _pending = new();
    private long _pressRemaining;
    private long _releaseRemaining;
    private long _releaseAfterPress = ReleaseCycles;
    private int _queuedRow = -1;
    private bool _queuedScanned;

    public string Name => "TRS-80 keyboard";

    /// <summary>Keys typed but not pressed yet.</summary>
    public IReadOnlyCollection<char> Pending => _pending;

    /// <summary>True when the character has a key (with or without Shift).</summary>
    public static bool CanType(char character) => TryMap(character, out _, out _, out _);

    public bool TryEnqueueInput(char character)
    {
        if (_pending.Count >= Capacity || !CanType(character))
        {
            return false;
        }

        _pending.Enqueue(character);
        return true;
    }

    /// <summary>Holds or releases one key of the matrix directly.</summary>
    public void SetKey(int row, int bit, bool pressed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(row, 7);
        ArgumentOutOfRangeException.ThrowIfNegative(bit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bit, 7);
        _rows[row] = (byte)(pressed ? _rows[row] | (1 << bit) : _rows[row] & ~(1 << bit));
    }

    public byte Read(uint offset)
    {
        if (_queuedRow >= 0 && !_queuedScanned && (offset & (1u << _queuedRow)) != 0)
        {
            // A pasted key can arrive while BASIC is testing RAM and not scanning the keyboard.
            _queuedScanned = true;
            _pressRemaining = Math.Max(_pressRemaining, PressCycles);
        }
        int result = 0;
        for (int row = 0; row < _rows.Length; row++)
        {
            if ((offset & (1u << row)) != 0)
            {
                result |= _rows[row];
            }
        }

        return (byte)result;
    }

    public void Write(uint offset, byte value)
    {
    }

    public void Reset()
    {
        _pending.Clear();
        Array.Clear(_rows);
        _pressRemaining = 0;
        _releaseRemaining = 0;
        _queuedRow = -1;
        _queuedScanned = false;
    }

    public void Advance(long cycles)
    {
        if (_queuedRow >= 0)
        {
            _pressRemaining = Math.Max(0, _pressRemaining - cycles);
            if (_pressRemaining == 0 && _queuedScanned)
            {
                Array.Clear(_rows);
                _queuedRow = -1;
                _releaseRemaining = _releaseAfterPress;
            }
        }
        else if (_releaseRemaining > 0)
        {
            _releaseRemaining -= cycles;
        }
        else if (_pending.TryDequeue(out char next) && TryMap(next, out int row, out int bit, out bool shift))
        {
            SetKey(row, bit, true);
            if (shift)
            {
                SetKey(ShiftRow, 0, true);
            }

            _pressRemaining = PressCycles;
            _queuedRow = row;
            _queuedScanned = false;
            _releaseAfterPress = next == '\r' ? ReturnReleaseCycles : ReleaseCycles;
        }
    }

    private static bool TryMap(char character, out int row, out int bit, out bool shift)
    {
        shift = false;
        char key = char.ToUpperInvariant(character);
        if (key is >= 'A' and <= 'Z')
        {
            int index = key - '@';
            (row, bit) = (index / 8, index % 8);
            return true;
        }

        (row, bit) = key switch
        {
            '@' => (0, 0),
            >= '0' and <= '7' => (4, key - '0'),
            '8' => (5, 0), '9' => (5, 1), ':' => (5, 2), ';' => (5, 3), ',' => (5, 4), '-' => (5, 5), '.' => (5, 6), '/' => (5, 7),
            '\r' => (6, 0), '\f' => (6, 1), '\u001B' or '\u0003' => (6, 2),
            ArrowUp => (6, 3), ArrowDown => (6, 4), ArrowLeft or '\b' or '\u007F' => (6, 5), ArrowRight => (6, 6),
            ' ' => (6, 7),
            _ => (-1, -1),
        };
        if (row >= 0)
        {
            return true;
        }

        shift = true;
        (row, bit) = key switch
        {
            '!' => (4, 1), '"' => (4, 2), '#' => (4, 3), '$' => (4, 4), '%' => (4, 5), '&' => (4, 6), '\'' => (4, 7),
            '(' => (5, 0), ')' => (5, 1), '*' => (5, 2), '+' => (5, 3), '<' => (5, 4), '=' => (5, 5), '>' => (5, 6), '?' => (5, 7),
            _ => (-1, -1),
        };
        return row >= 0;
    }
}
