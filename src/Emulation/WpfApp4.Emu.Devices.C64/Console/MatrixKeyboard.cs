using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Console;

// perf-reviewed 2026-12-02: zoptymalizowana macierz klawiatury (commit 80f5d4f, bez liczb w commicie).
/// <summary>
/// Klawiatura macierzowa (wiersz × 8 kolumn, aktywne 0) z wejściem z konsoli (wyjęte 1:1 z <c>CpcKeyboard</c>):
/// kolejka klawiszy (naciśnięcie <c>pressCycles</c>, przerwa <c>releaseCycles</c>), sekwencje ESC [ A/B/C/D = kursory.
/// Klawisze trzymane (gry czytają macierz co ramkę): ramka <c>ESC ] flagi kod</c> z <c>PcTerminal</c> (bit0 = wciśnięty, bit1 = prefiks E0, kod set 2)
/// wciska klawisz do ramki zwolnienia (co najmniej <c>pressCycles</c>, żeby skan firmware go zobaczył); tak samo <see cref="SetKey"/>.
/// Klawisz z kolejki ustala SHIFT na czas swojego wciśnięcia, poza nim SHIFT = stan trzymany.
/// Wzór kolejki: <c>Trs80Keyboard</c>.
/// </summary>
public class MatrixKeyboard : IDevice, IConsoleEndpoint, IC64KeyMatrix
{
    private const int Columns = 8, Capacity = 256, EscapeCycles = 100_000, Escape = 0x1B;

    private readonly long _pressCycles, _releaseCycles;
    private readonly (int Row, int Bit) _shift, _esc;
    private readonly object _gate = new();
    private readonly bool[,] _keys;
    private readonly bool[,] _held;
    private readonly long[,] _heldSince;
    private readonly List<(int Row, int Bit, long Due)> _deferredReleases = [];
    private long _now;
    private byte _frameFlags;
    private readonly Queue<Key> _pending = new();
    private readonly byte[] _rowPressed;
    private TaskCompletionSource? _spaceWaiter;
    private Key? _pressed;
    private long _pressRemaining;
    private long _gapRemaining;
    private long _escapeRemaining;
    private long _heldPressWindowUntil;
    private int _escapeState; // 0 – brak, 1 – po ESC, 2 – po ESC [, 3 – po ESC ] (flagi), 4 – po flagach (kod)
    private volatile bool _hasPendingWork;

    private readonly record struct Key(int Row, int Bit, bool Shift);

    public MatrixKeyboard(MatrixKeyLayout layout, string name, long pressCycles, long releaseCycles)
    {
        Layout = layout;
        Name = name;
        _pressCycles = pressCycles;
        _releaseCycles = releaseCycles;
        _shift = layout.Positions["SHIFT"];
        _esc = layout.Positions["ESC"];
        _keys = new bool[layout.Rows, Columns];
        _held = new bool[layout.Rows, Columns];
        _heldSince = new long[layout.Rows, Columns];
        _rowPressed = new byte[layout.Rows];
    }

    public MatrixKeyLayout Layout { get; }
    public string Name { get; }
    public event Action<byte>? OutputByte { add { } remove { } }

    public byte ReadRow(int row)
    {
        if (row < 0 || row >= Layout.Rows) return 0xFF;
        var pressed = (byte)(Volatile.Read(ref _rowPressed[row]) | ExtraPressedBits(row));
        return (byte)~pressed;
    }

    /// <summary>Dodatkowe wciśnięte bity wiersza spoza macierzy (CPC: joystick w wierszu 9); wołane pod blokadą.</summary>
    protected virtual byte ExtraPressedBits(int row) => 0;

    public void SetKey(int row, int column, bool pressed)
    {
        if (row < 0 || row >= Layout.Rows) throw new ArgumentOutOfRangeException(nameof(row));
        if (column is < 0 or >= Columns) throw new ArgumentOutOfRangeException(nameof(column));
        lock (_gate)
        {
            _held[row, column] = pressed;
            UpdateRowCache(row);
        }
    }

    // Ramka stanu: wciśnięcie od razu, zwolnienie nie wcześniej niż pressCycles po wciśnięciu (krótkie stuknięcie między skanami firmware by zginęło).
    private void SetHeld(int row, int bit, bool pressed)
    {
        _deferredReleases.RemoveAll(release => release.Row == row && release.Bit == bit);
        if (pressed)
        {
            if (!_held[row, bit])
            {
                _heldSince[row, bit] = _now;
                var until = _now + _pressCycles;
                if (until > _heldPressWindowUntil) _heldPressWindowUntil = until;
            }
            _held[row, bit] = true;
            UpdateRowCache(row);
            return;
        }

        var due = _heldSince[row, bit] + _pressCycles;
        if (_held[row, bit] && due > _now) _deferredReleases.Add((row, bit, due));
        else
        {
            _held[row, bit] = false;
            UpdateRowCache(row);
        }
    }

    public virtual void SetRestore(bool pressed) { }

    public bool TryEnqueueInput(byte value)
    {
        lock (_gate)
        {
            var result = EnqueueHostByte(value);
            _hasPendingWork = HasWork();
            return result;
        }
    }

    /// <summary>
    /// Kolejkuje cały tekst albo nic: false, gdy może się nie zmieścić (liczony jest każdy bajt, także ten bez klawisza).
    /// </summary>
    public bool TryEnqueueText(ReadOnlySpan<byte> text)
    {
        lock (_gate)
        {
            // Samotny ESC z poprzedniego wywołania dołoży jeszcze jeden klawisz.
            if (text.Length > Capacity - _pending.Count - (_escapeState == 1 ? 1 : 0)) return false;
            foreach (byte value in text) _ = EnqueueHostByte(value);
            _hasPendingWork = HasWork();
            return true;
        }
    }

    public ValueTask WaitForInputSpaceAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_pending.Count < Capacity) return ValueTask.CompletedTask;
            _spaceWaiter ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return new ValueTask(_spaceWaiter.Task.WaitAsync(cancellationToken));
        }
    }

    public void Reset()
    {
        TaskCompletionSource? waiter;
        lock (_gate)
        {
            Array.Clear(_keys);
            Array.Clear(_held);
            for (var row = 0; row < _rowPressed.Length; row++) Volatile.Write(ref _rowPressed[row], 0);
            _deferredReleases.Clear();
            _pending.Clear();
            _pressed = null;
            _pressRemaining = _gapRemaining = _escapeRemaining = _heldPressWindowUntil = 0;
            _escapeState = 0;
            _hasPendingWork = false;
            waiter = _spaceWaiter;
            _spaceWaiter = null;
        }
        waiter?.TrySetResult();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (!_hasPendingWork) return;
        lock (_gate)
        {
            if (!HasWork())
            {
                _hasPendingWork = false;
                return;
            }
            _now += cycles;
            if (_deferredReleases.Count > 0)
            {
                foreach (var (row, bit, due) in _deferredReleases)
                {
                    if (due <= _now)
                    {
                        _held[row, bit] = false;
                        UpdateRowCache(row);
                    }
                }
                _deferredReleases.RemoveAll(release => release.Due <= _now);
            }

            if (_escapeState != 0)
            {
                _escapeRemaining -= cycles;
                if (_escapeRemaining <= 0)
                {
                    // ESC bez sekwencji: samotny klawisz ESC (przeterminowana sekwencja ESC [ jest odrzucana).
                    if (_escapeState == 1 && _pending.Count < Capacity) _pending.Enqueue(new Key(_esc.Row, _esc.Bit, false));
                    _escapeState = 0;
                    _escapeRemaining = 0;
                }
            }

            var remaining = cycles;
            while (true)
            {
                if (_pressed is null && _gapRemaining == 0 && _pending.Count > 0) StartNextKey();
                if (remaining == 0) break;
                if (_pressed is null)
                {
                    if (_gapRemaining == 0) break;
                    var gap = Math.Min(remaining, _gapRemaining);
                    _gapRemaining -= gap;
                    remaining -= gap;
                    continue;
                }

                var step = Math.Min(remaining, _pressRemaining);
                _pressRemaining -= step;
                remaining -= step;
                if (_pressRemaining == 0) ReleaseKey();
            }

            _hasPendingWork = HasWork();
        }
    }

    private void StartNextKey()
    {
        var key = _pending.Dequeue();
        _pressed = key;
        _pressRemaining = _pressCycles;
        _keys[key.Row, key.Bit] = true; // SHIFT klawisza z kolejki ustala ReadRow
        UpdateRowCache(key.Row);
        if (key.Row != _shift.Row) UpdateRowCache(_shift.Row);
        _spaceWaiter?.TrySetResult();
        _spaceWaiter = null;
    }

    private void ReleaseKey()
    {
        var key = _pressed!.Value;
        _keys[key.Row, key.Bit] = false;
        _pressed = null;
        _gapRemaining = _releaseCycles;
        UpdateRowCache(key.Row);
        if (key.Row != _shift.Row) UpdateRowCache(_shift.Row);
    }

    private bool HasWork() =>
        _deferredReleases.Count > 0
        || _escapeState != 0
        || _pressed is not null
        || _gapRemaining > 0
        || _pending.Count > 0
        || _now < _heldPressWindowUntil;

    private void UpdateRowCache(int row)
    {
        byte pressed = 0;
        for (var bit = 0; bit < Columns; bit++)
            if (_keys[row, bit] || _held[row, bit]) pressed |= (byte)(1 << bit);
        // Znak z kolejki niesie własny SHIFT ('"' = SHIFT+2, ':' bez SHIFT) niezależnie od trzymanego SHIFT.
        if (row == _shift.Row && _pressed is { } queued)
            pressed = queued.Shift ? (byte)(pressed | (1 << _shift.Bit)) : (byte)(pressed & ~(1 << _shift.Bit));
        Volatile.Write(ref _rowPressed[row], pressed);
    }

    private bool EnqueueHostByte(byte value)
    {
        if (_escapeState == 0)
        {
            if (value == Escape)
            {
                _escapeState = 1;
                _escapeRemaining = EscapeCycles;
                return true;
            }
            return EnqueueChar((char)value);
        }

        if (_escapeState == 1)
        {
            if (value is (byte)'[' or (byte)']')
            {
                _escapeState = value == '[' ? 2 : 3;
                _escapeRemaining = EscapeCycles;
                return true;
            }
            if (_pending.Count >= Capacity - 1) return false;
            _escapeState = 0;
            _escapeRemaining = 0;
            _pending.Enqueue(new Key(_esc.Row, _esc.Bit, false));
            return EnqueueChar((char)value);
        }

        if (_escapeState == 3)
        {
            _frameFlags = value;
            _escapeState = 4;
            return true;
        }

        if (_escapeState == 4)
        {
            if (Layout.TryMapSet2(value, (_frameFlags & 2) != 0, out var position))
                SetHeld(position.Row, position.Bit, (_frameFlags & 1) != 0);
            _escapeState = 0;
            _escapeRemaining = 0;
            return true;
        }

        var c = (char)value;
        if (c is 'A' or 'B' or 'C' or 'D')
        {
            if (_pending.Count >= Capacity) return false;
            var (row, bit) = c switch
            {
                'A' => Layout.Positions["UP"],
                'B' => Layout.Positions["DOWN"],
                'C' => Layout.Positions["RIGHT"],
                _ => Layout.Positions["LEFT"],
            };
            _pending.Enqueue(new Key(row, bit, false));
        }
        _escapeState = 0;
        _escapeRemaining = 0;
        return true;
    }

    private bool EnqueueChar(char c)
    {
        if (!Layout.TryMap(c, out var key, out var shift)) return true;
        if (_pending.Count >= Capacity) return false;
        _pending.Enqueue(new Key(key.Row, key.Bit, shift));
        return true;
    }
}
