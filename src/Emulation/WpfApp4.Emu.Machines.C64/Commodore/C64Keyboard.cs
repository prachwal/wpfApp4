using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;

namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Small host-input matrix for the C64 keys used by machine tests and the terminal bridge.</summary>
public sealed class C64Keyboard : IDevice, IConsoleEndpoint, IConsoleBreakEndpoint, IC64KeyMatrix
{
    private const int Capacity = 256;
    private const long KeyPressCycles = 100_000;
    /// <summary>Przerwa bez żadnego klawisza między kolejnymi znakami (~2 przeskany KERNAL-a): bez niej ten sam klawisz pod rząd (EE) i zmiana klawisza z Shiftem zlewają się w jeden.</summary>
    private const long KeyReleaseGapCycles = 40_000;
    private long _releaseGapCycles;
    private const long EscapeSequenceCycles = 100_000;
    private const byte Escape = 0x1B;
    private readonly object _advanceGate = new();
    private readonly object _gate = new();
    private readonly Queue<HostKey> _pending = new();
    private readonly bool[,] _keys = new bool[8, 8];
    private readonly bool[,] _held = new bool[8, 8]; // klawisze trzymane wprost (klawiatura ekranowa), niezalezne od kolejki znakow
    private TaskCompletionSource? _spaceWaiter;
    private int _pressedRow = -1, _pressedColumn = -1;
    private bool _pressedShift;
    private long _pressCyclesRemaining;
    private long _escapeCyclesRemaining;
    private byte _escapeState;
    private int _escapeParameter;
    private HostKey _pendingEscapeKey;

    private readonly record struct HostKey(int Row, int Column, bool Shift = false);

    public sealed record KeyState(int Row, int Column, bool Shift);
    public sealed record KeyboardState(KeyState[] Pending, bool[] Keys, bool[] Held, int Row, int Column,
        bool Shift, long PressCycles, long ReleaseCycles, long EscapeCycles, byte EscapeState,
        int EscapeParameter, KeyState PendingEscapeKey);

    public KeyboardState CaptureState()
    {
        lock (_advanceGate)
        lock (_gate)
        {
            static bool[] Flatten(bool[,] matrix)
            {
                var result = new bool[64];
                for (int row = 0; row < 8; row++)
                    for (int column = 0; column < 8; column++) result[row * 8 + column] = matrix[row, column];
                return result;
            }
            return new(_pending.Select(key => new KeyState(key.Row, key.Column, key.Shift)).ToArray(), Flatten(_keys), Flatten(_held),
                _pressedRow, _pressedColumn, _pressedShift, _pressCyclesRemaining, _releaseGapCycles, _escapeCyclesRemaining,
                _escapeState, _escapeParameter, new(_pendingEscapeKey.Row, _pendingEscapeKey.Column, _pendingEscapeKey.Shift));
        }
    }

    public void RestoreState(KeyboardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        static bool ValidKey(KeyState key) => key.Row is >= 0 and < 8 && key.Column is >= 0 and < 8;
        if (state.Keys.Length != 64 || state.Held.Length != 64 || state.Pending.Length > Capacity
            || state.Pending.Any(key => !ValidKey(key)) || !ValidKey(state.PendingEscapeKey)
            || !((state.Row == -1 && state.Column == -1) || (state.Row is >= 0 and < 8 && state.Column is >= 0 and < 8))
            || state.PressCycles < 0 || state.ReleaseCycles < 0 || state.EscapeCycles < 0 || state.EscapeState > 5)
            throw new ArgumentException("Invalid keyboard state.", nameof(state));
        TaskCompletionSource? waiter;
        lock (_advanceGate)
        lock (_gate)
        {
            _pending.Clear();
            foreach (var key in state.Pending) _pending.Enqueue(new(key.Row, key.Column, key.Shift));
            for (int row = 0; row < 8; row++)
                for (int column = 0; column < 8; column++)
                { _keys[row, column] = state.Keys[row * 8 + column]; _held[row, column] = state.Held[row * 8 + column]; }
            _pressedRow = state.Row; _pressedColumn = state.Column; _pressedShift = state.Shift;
            _pressCyclesRemaining = state.PressCycles; _releaseGapCycles = state.ReleaseCycles;
            _escapeCyclesRemaining = state.EscapeCycles; _escapeState = state.EscapeState; _escapeParameter = state.EscapeParameter;
            _pendingEscapeKey = new(state.PendingEscapeKey.Row, state.PendingEscapeKey.Column, state.PendingEscapeKey.Shift);
            waiter = _spaceWaiter; _spaceWaiter = null;
        }
        waiter?.TrySetResult();
    }

    public string Name => "C64 keyboard";

    /// <summary>Zmiana stanu klawisza RESTORE (true = wcisniety); maszyna podaje to na linie NMI.</summary>
    public event Action<bool>? RestoreChanged;

    public void SetKey(int row, int column, bool pressed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(row, 7);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(column, 7);
        lock (_gate) _held[row, column] = pressed;
    }

    public void SetRestore(bool pressed) => RestoreChanged?.Invoke(pressed);

    public byte BreakCharacter => Escape;
    public event Action<byte>? OutputByte { add { } remove { } }

    public bool TryEnqueueInput(byte value)
    {
        lock (_gate) return EnqueueHostByte(value);
    }

    /// <summary>
    /// Kolejkuje cały tekst albo nic: false, gdy może się nie zmieścić (liczony jest każdy bajt, także ten bez klawisza).
    /// </summary>
    public bool TryEnqueueText(ReadOnlySpan<byte> text)
    {
        lock (_gate)
        {
            // Rozpoczęta lub odłożona sekwencja ESC dołoży jeszcze jeden klawisz.
            if (text.Length > Capacity - _pending.Count - (_escapeState != 0 ? 1 : 0)) return false;
            foreach (byte value in text) _ = EnqueueHostByte(value);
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

    public byte ReadColumns(byte selectedRows)
        => ReadOppositeLines(selectedRows, transpose: false);

    public byte ReadRows(byte selectedColumns)
        => ReadOppositeLines(selectedColumns, transpose: true);

    private byte ReadOppositeLines(byte selectedLines, bool transpose)
    {
        lock (_gate)
        {
            var lowLines = (byte)~selectedLines;
            byte lowOppositeLines = 0;
            bool changed;
            do
            {
                changed = false;
                for (var line = 0; line < 8; line++)
                {
                    if ((lowLines & (1 << line)) == 0) continue;
                    for (var oppositeLine = 0; oppositeLine < 8; oppositeLine++)
                    {
                        if (!IsPressed(line, oppositeLine, transpose)
                            || (lowOppositeLines & (1 << oppositeLine)) != 0) continue;
                        lowOppositeLines |= (byte)(1 << oppositeLine);
                        changed = true;
                    }
                }
                for (var oppositeLine = 0; oppositeLine < 8; oppositeLine++)
                {
                    if ((lowOppositeLines & (1 << oppositeLine)) == 0) continue;
                    for (var line = 0; line < 8; line++)
                    {
                        if (!IsPressed(line, oppositeLine, transpose)
                            || (lowLines & (1 << line)) != 0) continue;
                        lowLines |= (byte)(1 << line);
                        changed = true;
                    }
                }
            } while (changed);

            return (byte)~lowOppositeLines;
        }
    }

    private bool IsPressed(int line, int oppositeLine, bool transpose)
        => transpose ? _keys[oppositeLine, line] || _held[oppositeLine, line] : _keys[line, oppositeLine] || _held[line, oppositeLine];

    public void Reset()
    {
        TaskCompletionSource? waiter;
        lock (_advanceGate)
        {
            lock (_gate)
            {
                _pending.Clear();
                _releaseGapCycles = 0;
                Array.Clear(_keys);
                Array.Clear(_held);
                _pressedRow = _pressedColumn = -1;
                _pressedShift = false;
                _pressCyclesRemaining = 0;
                _escapeCyclesRemaining = 0;
                _escapeState = 0;
                _escapeParameter = 0;
                _pendingEscapeKey = default;
                waiter = _spaceWaiter;
                _spaceWaiter = null;
            }
        }
        waiter?.TrySetResult();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        // Wołane w każdym cyklu CPU; bezczynna klawiatura (brak klawisza, przerwy, kolejki i sekwencji ESC) nic tu nie zmienia, więc bez trzech blokad.
        if (Volatile.Read(ref _pressedRow) < 0 && Volatile.Read(ref _releaseGapCycles) == 0 && Volatile.Read(ref _escapeState) == 0 && _pending.Count == 0) return;

        lock (_advanceGate)
        {
            var remaining = cycles;
            while (remaining > 0)
            {
                bool hasPressedKey;
                lock (_gate) hasPressedKey = _pressedRow >= 0;
                if (!hasPressedKey && _releaseGapCycles > 0)
                {
                    var waited = Math.Min(remaining, _releaseGapCycles);
                    _releaseGapCycles -= waited;
                    remaining -= waited;
                    continue;
                }
                if (!hasPressedKey) TryStartNextKey();

                lock (_gate)
                {
                    FlushDeferredKey();
                    var hasKeyTimer = _pressedRow >= 0;
                    var hasEscapeTimer = _escapeState is >= 1 and <= 3 && _escapeCyclesRemaining > 0;
                    if (!hasKeyTimer && !hasEscapeTimer) return;

                    var elapsed = remaining;
                    if (hasKeyTimer) elapsed = Math.Min(elapsed, _pressCyclesRemaining);
                    if (hasEscapeTimer) elapsed = Math.Min(elapsed, _escapeCyclesRemaining);

                    if (hasKeyTimer) _pressCyclesRemaining -= elapsed;
                    if (hasEscapeTimer) _escapeCyclesRemaining -= elapsed;
                    remaining -= elapsed;

                    if (hasKeyTimer && _pressCyclesRemaining == 0)
                    {
                        _keys[_pressedRow, _pressedColumn] = false;
                        if (_pressedShift) _keys[1, 7] = false;
                        _pressedRow = _pressedColumn = -1;
                        _pressedShift = false;
                        _releaseGapCycles = KeyReleaseGapCycles;
                    }

                    if (hasEscapeTimer && _escapeCyclesRemaining == 0)
                    {
                        if (_escapeState == 1)
                        {
                            _escapeState = 5;
                            _escapeParameter = 0;
                            _pendingEscapeKey = new HostKey(7, 7);
                            FlushDeferredKey();
                        }
                        else
                        {
                            _escapeState = 0;
                            _escapeParameter = 0;
                        }
                    }
                }
            }
        }
    }

    private bool TryStartNextKey()
    {
        TaskCompletionSource? waiter = null;
        var started = false;
        lock (_gate)
        {
            while (_pending.Count > 0)
            {
                var key = _pending.Dequeue();
                waiter ??= _spaceWaiter;
                if (waiter is not null) _spaceWaiter = null;

                _keys[key.Row, key.Column] = true;
                if (key.Shift) _keys[1, 7] = true;
                _pressedRow = key.Row;
                _pressedColumn = key.Column;
                _pressedShift = key.Shift;
                _pressCyclesRemaining = KeyPressCycles;
                started = true;
                break;
            }
            FlushDeferredKey();
        }
        waiter?.TrySetResult();
        return started;
    }

    private static bool TryMap(byte value, out int row, out int column)
    {
        (row, column) = char.ToUpperInvariant((char)value) switch
        {
            'A' => (1, 2), 'W' => (1, 1), 'Z' => (1, 4), 'S' => (1, 5), 'E' => (1, 6), '3' => (1, 0), '4' => (1, 3),
            'R' => (2, 1), 'D' => (2, 2), 'F' => (2, 5), 'C' => (2, 4), 'T' => (2, 6), 'X' => (2, 7), '5' => (2, 0), '6' => (2, 3),
            'Y' => (3, 1), 'G' => (3, 2), 'H' => (3, 5), 'B' => (3, 4), 'U' => (3, 6), 'V' => (3, 7), '7' => (3, 0), '8' => (3, 3),
            'I' => (4, 1), 'J' => (4, 2), 'K' => (4, 5), 'M' => (4, 4), 'O' => (4, 6), 'N' => (4, 7), '9' => (4, 0), '0' => (4, 3),
            'P' => (5, 1), 'L' => (5, 2), '+' => (5, 0), '-' => (5, 3), '.' => (5, 4), ':' => (5, 5), '@' => (5, 6), ',' => (5, 7),
            '*' => (6, 1), ';' => (6, 2), '=' => (6, 5), '^' => (6, 6), '/' => (6, 7),
            '1' => (7, 0), '2' => (7, 3), ' ' => (7, 4), 'Q' => (7, 6),
            '\r' or '\n' => (0, 1), '\b' or '\u007F' => (0, 0),
            _ => (-1, -1)
        };
        return row >= 0;
    }

    private bool EnqueueHostByte(byte value)
    {
        if (_escapeState == 5)
        {
            if (!FlushDeferredKey()) return false;
            return EnqueueHostByte(value);
        }

        if (_escapeState == 0)
        {
            if (value == Escape)
            {
                _escapeState = 1;
                _escapeCyclesRemaining = EscapeSequenceCycles;
                return true;
            }
            return EnqueueMapped(value);
        }

        if (value == Escape)
        {
            _escapeState = 1;
            _escapeCyclesRemaining = EscapeSequenceCycles;
            return true;
        }

        if (_escapeState == 1)
        {
            if (value is (byte)'[' or (byte)'O')
            {
                _escapeState = value == (byte)'[' ? (byte)2 : (byte)3;
                _escapeCyclesRemaining = EscapeSequenceCycles;
                _escapeParameter = 0;
                return true;
            }

            _escapeState = 0;
            _escapeCyclesRemaining = 0;
            _escapeParameter = 0;
            return EnqueueHostByte(value);
        }

        if (value is < 0x40 or > 0x7E)
        {
            if (_escapeState == 2)
            {
                if (value is >= (byte)'0' and <= (byte)'9' && _escapeParameter >= 0)
                    _escapeParameter = Math.Min(100, _escapeParameter * 10 + value - (byte)'0');
                else
                    _escapeParameter = -1;
            }
            _escapeCyclesRemaining = EscapeSequenceCycles;
            return true;
        }

        HostKey? key = value switch
        {
            (byte)'A' => new HostKey(0, 7, Shift: true),
            (byte)'B' => new HostKey(0, 7),
            (byte)'C' => new HostKey(0, 2),
            (byte)'D' => new HostKey(0, 2, Shift: true),
            (byte)'H' => new HostKey(6, 3),
            (byte)'~' when _escapeParameter == 1 => new HostKey(6, 3),
            (byte)'~' when _escapeParameter == 3 => new HostKey(0, 0),
            // Klawisze funkcyjne i HOME/CLR/INST z terminala (ESC [ n ~): n = 11..18 to C64 F1..F8 (parzyste = Shift+nieparzyste), 19 = CLR, 20 = INST.
            (byte)'~' when _escapeParameter is >= 11 and <= 18 => FunctionKey(_escapeParameter),
            (byte)'~' when _escapeParameter == 19 => new HostKey(6, 3, Shift: true),
            (byte)'~' when _escapeParameter == 20 => new HostKey(0, 0, Shift: true),
            _ => null
        };
        if (key is { } mappedKey && _pending.Count == Capacity)
        {
            _escapeState = 5;
            _escapeCyclesRemaining = 0;
            _escapeParameter = 0;
            _pendingEscapeKey = mappedKey;
            return true;
        }
        _escapeState = 0;
        _escapeCyclesRemaining = 0;
        _escapeParameter = 0;
        return key is null || Enqueue(key.Value);
    }

    // Kody PETSCII klawiszy specjalnych (to wysyla terminal): F1-F8, kursory, HOME/CLR, DEL/INST, RUN/STOP. F2/F4/F6/F8 to Shift+F1/F3/F5/F7.
    private static bool TryMapPetscii(byte value, out HostKey key)
    {
        key = value switch
        {
            0x85 => new HostKey(0, 4), 0x86 => new HostKey(0, 5), 0x87 => new HostKey(0, 6), 0x88 => new HostKey(0, 3),
            0x89 => new HostKey(0, 4, Shift: true), 0x8A => new HostKey(0, 5, Shift: true), 0x8B => new HostKey(0, 6, Shift: true), 0x8C => new HostKey(0, 3, Shift: true),
            0x11 => new HostKey(0, 7), 0x91 => new HostKey(0, 7, Shift: true),
            0x1D => new HostKey(0, 2), 0x9D => new HostKey(0, 2, Shift: true),
            0x13 => new HostKey(6, 3), 0x93 => new HostKey(6, 3, Shift: true),
            0x14 => new HostKey(0, 0), 0x94 => new HostKey(0, 0, Shift: true),
            0x03 => new HostKey(7, 7),
            _ => default
        };
        return value is >= 0x85 and <= 0x8C or 0x11 or 0x91 or 0x1D or 0x9D or 0x13 or 0x93 or 0x14 or 0x94 or 0x03;
    }

    private static HostKey FunctionKey(int parameter)
    {
        var column = ((parameter - 11) / 2) switch { 0 => 4, 1 => 5, 2 => 6, _ => 3 }; // F1, F3, F5, F7
        return new HostKey(0, column, Shift: (parameter & 1) == 0);
    }

    private bool EnqueueMapped(byte value)
    {
        if (TryMapPetscii(value, out var petsciiKey)) return Enqueue(petsciiKey);
        if (TryMapShifted(value, out var shiftedKey)) return Enqueue(shiftedKey);
        if (!TryMap(value, out var row, out var column)) return true;
        if (_pending.Count == Capacity) return false;
        _pending.Enqueue(new HostKey(row, column));
        return true;
    }

    private static bool TryMapShifted(byte value, out HostKey key)
    {
        key = value switch
        {
            (byte)'!' => new HostKey(7, 0, Shift: true),
            (byte)'"' => new HostKey(7, 3, Shift: true),
            (byte)'#' => new HostKey(1, 0, Shift: true),
            (byte)'$' => new HostKey(1, 3, Shift: true),
            (byte)'%' => new HostKey(2, 0, Shift: true),
            (byte)'&' => new HostKey(2, 3, Shift: true),
            (byte)'\'' => new HostKey(3, 0, Shift: true),
            (byte)'(' => new HostKey(3, 3, Shift: true),
            (byte)')' => new HostKey(4, 0, Shift: true),
            (byte)'?' => new HostKey(6, 7, Shift: true),
            (byte)'<' => new HostKey(5, 7, Shift: true),
            (byte)'>' => new HostKey(5, 4, Shift: true),
            (byte)'_' => new HostKey(5, 3, Shift: true),
            _ => default
        };
        return value is (byte)'!' or (byte)'"' or (byte)'#' or (byte)'$' or (byte)'%'
            or (byte)'&' or (byte)'\'' or (byte)'(' or (byte)')' or (byte)'?'
            or (byte)'<' or (byte)'>' or (byte)'_';
    }

    private bool Enqueue(HostKey key)
    {
        if (_pending.Count == Capacity) return false;
        _pending.Enqueue(key);
        return true;
    }

    private bool FlushDeferredKey()
    {
        if (_escapeState != 5) return true;
        if (!Enqueue(_pendingEscapeKey)) return false;
        _escapeState = 0;
        _escapeCyclesRemaining = 0;
        _pendingEscapeKey = default;
        return true;
    }
}
