using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>
/// Virtual absolute mouse device mapped at I/O ports 310h–317h (IRQ 12).
/// Provides 16-bit normalized absolute coordinates (0..65535) and 3 buttons, latched atomically on port 310h read.
/// </summary>
public sealed class VirtualAbsoluteMouse(Action? requestIrq12 = null) : IPortMapped
{
    public const ushort DefaultBasePort = 0x310;
    public const int DefaultIrq = 12;

    private readonly Lock _gate = new();
    private ushort _x, _y, _latchedX, _latchedY;
    private byte _buttons, _latchedButtons;
    private bool _enabled, _dirty, _pendingIrq;
    private volatile bool _hasPendingHostState;

    public IReadOnlyList<PortRange> Ports { get; } = [new(DefaultBasePort, DefaultBasePort + 7)];

    public string Name => "Virtual absolute mouse";

    public VirtualAbsoluteMouseState CaptureState()
    {
        lock (_gate)
        {
            return new(1, _x, _y, _latchedX, _latchedY, _buttons, _latchedButtons,
                _enabled, _dirty, _pendingIrq, _hasPendingHostState);
        }
    }

    public static void ValidateState(VirtualAbsoluteMouseState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != 1 || (state.Buttons & 0xF8) != 0 || (state.LatchedButtons & 0xF8) != 0)
            throw new InvalidDataException("Stan myszy absolutnej zawiera nieprawidłową wersję lub przyciski.");
    }

    public void RestoreState(VirtualAbsoluteMouseState state)
    {
        ValidateState(state);
        lock (_gate)
        {
            _x = state.X;
            _y = state.Y;
            _latchedX = state.LatchedX;
            _latchedY = state.LatchedY;
            _buttons = state.Buttons;
            _latchedButtons = state.LatchedButtons;
            _enabled = state.Enabled;
            _dirty = state.Dirty;
            _pendingIrq = state.PendingIrq;
            _hasPendingHostState = state.HasPendingHostState;
        }
    }

    public bool Enabled
    {
        get
        {
            lock (_gate) return _enabled;
        }
    }

    /// <summary>Updates normalized absolute coordinates (0..65535) and button mask (bits 0..2: L, R, M) from the host.</summary>
    public void SetState(ushort x, ushort y, byte buttons)
    {
        buttons = (byte)(buttons & 0x07);
        lock (_gate)
        {
            if (_x != x || _y != y || _buttons != buttons)
            {
                _x = x;
                _y = y;
                _buttons = buttons;
                _dirty = true;
                _pendingIrq = true;
                _hasPendingHostState = true;
            }
        }
    }

    public byte In(ushort port)
    {
        switch (port)
        {
            case 0x310:
                lock (_gate)
                {
                    _latchedX = _x;
                    _latchedY = _y;
                    _latchedButtons = _buttons;
                    byte status = (byte)(0x01 | (_dirty ? 0x02 : 0x00));
                    _dirty = false;
                    return status;
                }
            case 0x311:
                lock (_gate) return (byte)(_latchedX & 0xFF);
            case 0x312:
                lock (_gate) return (byte)((_latchedX >> 8) & 0xFF);
            case 0x313:
                lock (_gate) return (byte)(_latchedY & 0xFF);
            case 0x314:
                lock (_gate) return (byte)((_latchedY >> 8) & 0xFF);
            case 0x315:
                lock (_gate) return _latchedButtons;
            case 0x316:
                return (byte)'W';
            case 0x317:
                return (byte)'M';
            default:
                return 0xFF;
        }
    }

    public void Out(ushort port, byte value)
    {
        if (port != 0x310)
        {
            return;
        }

        lock (_gate)
        {
            _enabled = (value & 1) != 0;
            if (!_enabled)
            {
                _pendingIrq = false;
            }
            else if (_dirty)
            {
                _pendingIrq = true;
                _hasPendingHostState = true;
            }
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        // perf-reviewed 2026-12-06: single volatile flag check on idle hot path with zero allocations.
        if (!_hasPendingHostState) return;

        bool fire;
        lock (_gate)
        {
            _hasPendingHostState = false;
            fire = _enabled && _pendingIrq;
            _pendingIrq = false;
        }

        if (fire) requestIrq12?.Invoke();
    }

    public void Reset()
    {
        lock (_gate)
        {
            _x = _y = _latchedX = _latchedY = 0;
            _buttons = _latchedButtons = 0;
            _enabled = _dirty = _pendingIrq = false;
            _hasPendingHostState = false;
        }
    }
}
