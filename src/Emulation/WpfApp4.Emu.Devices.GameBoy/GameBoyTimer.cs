namespace WpfApp4.Emu.Devices.GameBoy;

public readonly record struct GameBoyTimerState(ushort Divider, byte Counter, byte Modulo, byte Control, int ReloadDelay);

/// <summary>DMG divider and falling-edge TIMA timer, advanced once per CPU T-cycle.</summary>
public sealed class GameBoyTimer(GameBoyInterruptController interrupts)
{
    private ushort _divider;
    private byte _counter;
    private byte _modulo;
    private byte _control;
    private int _reloadDelay;

    public ushort Divider => _divider;

    public GameBoyTimerState CaptureState() => new(_divider, _counter, _modulo, _control, _reloadDelay);

    public void RestoreState(GameBoyTimerState state)
    {
        if ((state.Control & 0xF8) != 0 || state.ReloadDelay is < 0 or > 4)
            throw new ArgumentException("Invalid Game Boy timer state.", nameof(state));
        _divider = state.Divider;
        _counter = state.Counter;
        _modulo = state.Modulo;
        _control = state.Control;
        _reloadDelay = state.ReloadDelay;
    }

    public byte Read(ushort address) => address switch
    {
        0xFF04 => (byte)(_divider >> 8),
        0xFF05 => _counter,
        0xFF06 => _modulo,
        0xFF07 => (byte)(_control | 0xF8),
        _ => throw new ArgumentOutOfRangeException(nameof(address))
    };

    public void Write(ushort address, byte value)
    {
        switch (address)
        {
            case 0xFF04:
            {
                var previous = TimerSignal();
                _divider = 0;
                IncrementOnFallingEdge(previous);
                break;
            }
            case 0xFF05:
                _counter = value;
                if (_reloadDelay > 0) _reloadDelay = 0;
                break;
            case 0xFF06:
                _modulo = value;
                break;
            case 0xFF07:
            {
                var previous = TimerSignal();
                _control = (byte)(value & 7);
                IncrementOnFallingEdge(previous);
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(address));
        }
    }

    public void Tick()
    {
        if (_reloadDelay > 0 && --_reloadDelay == 0)
        {
            _counter = _modulo;
            interrupts.Request(GameBoyInterrupt.Timer);
        }

        var previous = TimerSignal();
        _divider++;
        IncrementOnFallingEdge(previous);
    }

    public void Reset()
    {
        _divider = 0;
        _counter = _modulo = _control = 0;
        _reloadDelay = 0;
    }

    private bool TimerSignal()
    {
        if ((_control & 4) == 0) return false;
        var bit = (_control & 3) switch { 0 => 9, 1 => 3, 2 => 5, _ => 7 };
        return ((_divider >> bit) & 1) != 0;
    }

    private void IncrementOnFallingEdge(bool previous)
    {
        if (previous && !TimerSignal() && _reloadDelay == 0)
        {
            if (_counter == 0xFF)
            {
                _counter = 0;
                _reloadDelay = 4;
            }
            else
            {
                _counter++;
            }
        }
    }
}
