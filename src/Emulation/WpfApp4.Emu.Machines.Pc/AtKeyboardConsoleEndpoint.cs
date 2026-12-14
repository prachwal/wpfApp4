using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Machines.Pc;

public readonly record struct AtKeyboardStrokeState(byte Code, bool Extended, bool Shifted, bool Control);
public readonly record struct AtKeyboardChangeState(byte Code, bool Extended, bool Pressed);
public sealed record AtKeyboardConsoleState(byte[] Input, AtKeyboardStrokeState[] Keys, AtKeyboardChangeState[] StateChanges,
    byte StateFlags, int EscapeState, int EscapeParameter, long EscapeWait);

/// <summary>Turns terminal input bytes into AT keyboard scan-code taps sent through the 8042.</summary>
// perf-reviewed 2026-12-03: Advance wołane przy każdym kroku CPU - bez oczekującego wejścia tylko odczyt liczby (bez blokady, bez tablicy);
// logi i napisy tylko przy zdarzeniu klawisza. Brak pomiaru przed/po (klasa przeniesiona bez zmiany logiki).
public sealed class AtKeyboardConsoleEndpoint : IDevice, IConsoleEndpoint, IKeyInputTrace
{
    private const int InputCapacity = 256;
    private const long EscapeTimeoutCycles = 120_000;
    private readonly Kbc8042 _controller;
    private readonly KeyInputLog _log = new();
    // Odrzucona głowa kolejki (stan/tap) jest logowana raz, dopóki nie zostanie przyjęta albo wyczyszczona.
    private bool _stateRejectLogged;
    private bool _tapRejectLogged;
    private readonly object _gate = new();
    private readonly Queue<byte> _input = new();
    // Liczba bajtów czekających w _input: zapisywana pod _gate, czytana bez blokady na gorącej ścieżce Advance.
    private volatile int _pendingInputCount;
    private readonly Queue<KeyStroke> _keys = new();
    // Zmiany stanu klawiszy trzymanych (ramka ESC ] flagi kod z PcTerminal); czekają, aż bufor 8042 je przyjmie, w kolejności.
    private readonly Queue<(byte Code, bool Extended, bool Pressed)> _stateChanges = new();
    private byte _stateFlags;
    private TaskCompletionSource? _spaceWaiter;
    private int _escapeState;
    private int _escapeParameter;
    private long _escapeWait;

    public AtKeyboardConsoleEndpoint(Kbc8042 controller)
    {
        _controller = controller;
        controller.OutputByteRead += b => _log.Add("host", "port 60h read", "port", true, [b], null);
    }

    public string Name => "AT keyboard input";
    public event Action<byte>? OutputByte { add { } remove { } }

    public IReadOnlyList<KeyInputEvent> KeyInputSince(long sequence) => _log.KeyInputSince(sequence);

    public AtKeyboardConsoleState CaptureState()
    {
        byte[] input;
        lock (_gate) input = _input.ToArray();
        return new AtKeyboardConsoleState(input,
            [.. _keys.Select(static key => new AtKeyboardStrokeState(key.Code, key.Extended, key.Shifted, key.Control))],
            [.. _stateChanges.Select(static change => new AtKeyboardChangeState(change.Code, change.Extended, change.Pressed))],
            _stateFlags, _escapeState, _escapeParameter, _escapeWait);
    }

    public static void ValidateState(AtKeyboardConsoleState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Input is null || state.Input.Length > InputCapacity || state.Keys is null || state.StateChanges is null
            || state.EscapeState is < 0 or > 5 || state.EscapeParameter is < 0 or > 99 || state.EscapeWait < 0)
            throw new InvalidDataException("Invalid AT keyboard input state.");
    }

    public void RestoreState(AtKeyboardConsoleState state)
    {
        ValidateState(state);
        TaskCompletionSource? waiter = null;
        lock (_gate)
        {
            _input.Clear();
            foreach (byte value in state.Input) _input.Enqueue(value);
            _pendingInputCount = _input.Count;
            if (_input.Count < InputCapacity) { waiter = _spaceWaiter; _spaceWaiter = null; }
        }
        waiter?.TrySetResult();
        _keys.Clear();
        foreach (AtKeyboardStrokeState key in state.Keys) _keys.Enqueue(new KeyStroke(key.Code, key.Extended, key.Shifted, key.Control));
        _stateChanges.Clear();
        foreach (AtKeyboardChangeState change in state.StateChanges) _stateChanges.Enqueue((change.Code, change.Extended, change.Pressed));
        _stateFlags = state.StateFlags;
        _escapeState = state.EscapeState;
        _escapeParameter = state.EscapeParameter;
        _escapeWait = state.EscapeWait;
        _stateRejectLogged = _tapRejectLogged = false;
    }

    public bool TryEnqueueInput(byte value)
    {
        lock (_gate)
        {
            if (_input.Count >= InputCapacity) return false;
            _input.Enqueue(value);
            _pendingInputCount = _input.Count;
            return true;
        }
    }

    public ValueTask WaitForInputSpaceAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_input.Count < InputCapacity) return ValueTask.CompletedTask;
            _spaceWaiter ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return new ValueTask(_spaceWaiter.Task.WaitAsync(cancellationToken));
        }
    }

    public void Advance(long cycles)
    {
        // Wołane przy każdym kroku procesora: bez oczekującego wejścia nie bierzemy blokady i nie alokujemy tablicy.
        var inputLength = 0;
        if (_pendingInputCount != 0)
        {
            byte[] input;
            TaskCompletionSource? waiter = null;
            lock (_gate)
            {
                input = _input.ToArray();
                _input.Clear();
                _pendingInputCount = 0;
                if (_spaceWaiter is not null) { waiter = _spaceWaiter; _spaceWaiter = null; }
            }
            waiter?.TrySetResult();
            foreach (var value in input) Parse(value);
            inputLength = input.Length;
        }

        if (_escapeState == 1 && inputLength == 0 && (_escapeWait += cycles) >= EscapeTimeoutCycles)
        {
            _escapeState = 0;
            _escapeWait = 0;
            _keys.Enqueue(new KeyStroke(0x76));
        }
        else if (inputLength > 0) _escapeWait = 0;

        while (_stateChanges.TryPeek(out var change))
        {
            if (!_controller.TrySendKey(change.Code, change.Pressed, change.Extended))
            {
                if (!_stateRejectLogged) { _stateRejectLogged = true; LogStateChange(change, false, _controller.LastRejectReason ?? "bufor 8042 pełny"); }
                break;
            }
            _stateChanges.Dequeue();
            _stateRejectLogged = false;
            LogStateChange(change, true, null);
        }

        if (_keys.TryPeek(out var key))
        {
            if (_controller.TrySendKeyTap(key.Code, key.Extended, key.Shifted, key.Control))
            {
                _keys.Dequeue();
                _tapRejectLogged = false;
                LogTap(key, true, null);
            }
            else if (!_tapRejectLogged)
            {
                _tapRejectLogged = true;
                LogTap(key, false, _controller.LastRejectReason ?? "bufor 8042 pełny");
            }
        }
    }

    // Alokacje tylko tu, przy zdarzeniu klawisza; Advance na gorącej ścieżce nie tworzy napisów.
    private void LogStateChange((byte Code, bool Extended, bool Pressed) change, bool delivered, string? reason) =>
        _log.Add("host", $"state {(change.Pressed ? "▼" : "▲")} {change.Code:X2}", "controller", delivered,
            change.Extended ? new byte[] { 0xE0, change.Code } : new byte[] { change.Code }, reason);

    private void LogTap(KeyStroke key, bool delivered, string? reason) =>
        _log.Add("host", $"tap {key.Code:X2}{(key.Shifted ? " +shift" : "")}{(key.Control ? " +ctrl" : "")}", "controller", delivered,
            key.Extended ? new byte[] { 0xE0, key.Code } : new byte[] { key.Code }, reason);

    public void Reset()
    {
        TaskCompletionSource? waiter;
        lock (_gate)
        {
            _input.Clear();
            _pendingInputCount = 0;
            waiter = _spaceWaiter;
            _spaceWaiter = null;
        }
        waiter?.TrySetResult();
        _keys.Clear();
        _stateChanges.Clear();
        _stateRejectLogged = _tapRejectLogged = false;
        _escapeState = _escapeParameter = 0;
        _escapeWait = 0;
    }

    private void Parse(byte value)
    {
        switch (_escapeState)
        {
            case 0:
                if (value == 0x1B) { _escapeState = 1; _escapeWait = 0; }
                else
                {
                    var queued = _keys.Count;
                    AddTypedKey(value);
                    if (_keys.Count > queued) _log.Add("host", $"text '{(char)value}'", "endpoint", true, [value], null);
                }
                return;
            case 1:
                if (value == (byte)']') { _escapeState = 4; return; }
                if (value is (byte)'[' or (byte)'O') { _escapeState = value == '[' ? 2 : 3; _escapeParameter = 0; return; }
                _escapeState = 0;
                _keys.Enqueue(new KeyStroke(0x76));
                Parse(value);
                return;
            case 3:
                _escapeState = 0;
                if (value is >= (byte)'P' and <= (byte)'S') AddFunctionKey(value - (byte)'P' + 1);
                else AddNavigation(value);
                return;
            case 4:
                _stateFlags = value;
                _escapeState = 5;
                return;
            case 5:
                _escapeState = 0;
                _stateChanges.Enqueue((value, (_stateFlags & 2) != 0, (_stateFlags & 1) != 0));
                _log.Add("host", $"ESC ] {_stateFlags:X2} {value:X2}", "endpoint", true, [value], null);
                return;
            default:
                if (value is >= (byte)'0' and <= (byte)'9') { _escapeParameter = Math.Min(_escapeParameter * 10 + value - '0', 99); return; }
                _escapeState = 0;
                if (value != '~') { AddNavigation(value); return; }
                switch (_escapeParameter)
                {
                    case 1: AddNavigation((byte)'H'); break;
                    case 2: _keys.Enqueue(new KeyStroke(0x70, Extended: true)); break;
                    case 3: _keys.Enqueue(new KeyStroke(0x71, Extended: true)); break;
                    case 4: AddNavigation((byte)'F'); break;
                    case 5: _keys.Enqueue(new KeyStroke(0x7D, Extended: true)); break;
                    case 6: _keys.Enqueue(new KeyStroke(0x7A, Extended: true)); break;
                    case 15: AddFunctionKey(5); break;
                    case 17: AddFunctionKey(6); break;
                    case 18: AddFunctionKey(7); break;
                    case 19: AddFunctionKey(8); break;
                    case 20: AddFunctionKey(9); break;
                    case 21: AddFunctionKey(10); break;
                    case 23: AddFunctionKey(11); break;
                    case 24: AddFunctionKey(12); break;
                }
                return;
        }
    }

    private void AddNavigation(byte value)
    {
        var code = value switch
        {
            (byte)'A' => (byte)0x75, (byte)'B' => (byte)0x72,
            (byte)'C' => (byte)0x74, (byte)'D' => (byte)0x6B,
            (byte)'H' => (byte)0x6C, (byte)'F' => (byte)0x69,
            _ => (byte)0
        };
        if (code != 0) _keys.Enqueue(new KeyStroke(code, Extended: true));
    }

    private void AddFunctionKey(int number)
    {
        ReadOnlySpan<byte> codes = [0x05, 0x06, 0x04, 0x0C, 0x03, 0x0B, 0x83, 0x0A, 0x01, 0x09, 0x78, 0x07];
        if (number is >= 1 and <= 12) _keys.Enqueue(new KeyStroke(codes[number - 1]));
    }

    private void AddTypedKey(byte value)
    {
        var control = value is >= 1 and <= 26 and not (0x08 or 0x09 or 0x0A or 0x0D);
        if (control) value += 0x40;
        if (value == 0x7F) { _keys.Enqueue(new KeyStroke(0x71, Extended: true)); return; }
        var character = (char)value;
        if (char.IsAsciiLetter(character))
        {
            var code = char.ToUpperInvariant(character) switch
            {
                'A' => 0x1C, 'B' => 0x32, 'C' => 0x21, 'D' => 0x23, 'E' => 0x24, 'F' => 0x2B,
                'G' => 0x34, 'H' => 0x33, 'I' => 0x43, 'J' => 0x3B, 'K' => 0x42, 'L' => 0x4B,
                'M' => 0x3A, 'N' => 0x31, 'O' => 0x44, 'P' => 0x4D, 'Q' => 0x15, 'R' => 0x2D,
                'S' => 0x1B, 'T' => 0x2C, 'U' => 0x3C, 'V' => 0x2A, 'W' => 0x1D, 'X' => 0x22,
                'Y' => 0x35, 'Z' => 0x1A, _ => 0
            };
            _keys.Enqueue(new KeyStroke((byte)code, Shifted: char.IsUpper(character), Control: control));
            return;
        }

        var key = character switch
        {
            '1' => (0x16, false), '!' => (0x16, true), '2' => (0x1E, false), '@' => (0x1E, true),
            '3' => (0x26, false), '#' => (0x26, true), '4' => (0x25, false), '$' => (0x25, true),
            '5' => (0x2E, false), '%' => (0x2E, true), '6' => (0x36, false), '^' => (0x36, true),
            '7' => (0x3D, false), '&' => (0x3D, true), '8' => (0x3E, false), '*' => (0x3E, true),
            '9' => (0x46, false), '(' => (0x46, true), '0' => (0x45, false), ')' => (0x45, true),
            '-' => (0x4E, false), '_' => (0x4E, true), '=' => (0x55, false), '+' => (0x55, true),
            '\b' => (0x66, false), '\t' => (0x0D, false), '\r' or '\n' => (0x5A, false),
            '[' => (0x54, false), '{' => (0x54, true), ']' => (0x5B, false), '}' => (0x5B, true),
            ';' => (0x4C, false), ':' => (0x4C, true), '\'' => (0x52, false), '"' => (0x52, true),
            '`' => (0x0E, false), '~' => (0x0E, true), '\\' => (0x5D, false), '|' => (0x5D, true),
            ',' => (0x41, false), '<' => (0x41, true), '.' => (0x49, false), '>' => (0x49, true),
            '/' => (0x4A, false), '?' => (0x4A, true), ' ' => (0x29, false), '\u001B' => (0x76, false),
            _ => (0, false)
        };
        if (key.Item1 != 0) _keys.Enqueue(new KeyStroke((byte)key.Item1, Shifted: key.Item2));
    }

    private readonly record struct KeyStroke(byte Code, bool Extended = false, bool Shifted = false, bool Control = false);
}
