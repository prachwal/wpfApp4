using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>
/// IBM PC game port at 201h: four RC axis timers and four active-low buttons. Bity 4–7 = przyciski,
/// aktywne przy zwarciu do masy, czyli 1 = puszczony; bity 0–3 = 1 przez czas ładowania RC po zapisie do 201h).
/// Bez karty port nie jest dekodowany i odczyt zwraca 0xFF (magistrala z podciągnięciami).
/// </summary>
// perf-reviewed 2026-12-20: Write × 10 M, Release best of 5: 173,74 → 175,75 ms, 0 B.
public sealed class PcGamePort : IPortMapped
{
    private const int AxisCount = 4;
    private const double MinimumPulseMicroseconds = 24.2;
    private readonly long _clockHz;
    private readonly short[] _axes = new short[AxisCount];
    private readonly long[] _remainingCycles = new long[AxisCount];
    private byte _buttons;

    public PcGamePort(long clockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
    }

    public string Name => "IBM PC game port";

    public PcGamePortState CaptureState() => new((short[])_axes.Clone(), (long[])_remainingCycles.Clone(), _buttons, FullScalePulseMicroseconds);

    public void RestoreState(PcGamePortState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Axes.Length != AxisCount || state.RemainingCycles.Length != AxisCount ||
            state.RemainingCycles.Any(static cycles => cycles < 0) || state.FullScalePulseMicroseconds is < 100 or > 10_000 ||
            (state.Buttons & 0xF0) != 0)
            throw new InvalidDataException("Invalid PC game port snapshot.");
        state.Axes.CopyTo(_axes, 0);
        state.RemainingCycles.CopyTo(_remainingCycles, 0);
        _buttons = state.Buttons;
        FullScalePulseMicroseconds = state.FullScalePulseMicroseconds;
    }

    public IReadOnlyList<PortRange> Ports => [new(0x201, 0x201)];

    public byte In(ushort port) => Read();

    /// <summary>Zapis do 201h (dowolna wartość) uruchamia cztery timery RC.</summary>
    public void Out(ushort port, byte value) => Write(value);

    /// <summary>Impuls przy maksymalnym wychyleniu osi w pełnych mikrosekundach. IBM: 100 kΩ daje 1124,2 µs.</summary>
    public int FullScalePulseMicroseconds { get; set; } = 1124;

    public void SetAxes(short x1, short y1, short x2, short y2)
    {
        _axes[0] = x1; _axes[1] = y1; _axes[2] = x2; _axes[3] = y2;
    }

    /// <summary>Bit 1 = wciśnięty przycisk 1–4.</summary>
    public void SetButtons(byte buttons) => _buttons = (byte)(buttons & 0x0F);

    public JoystickButtons GetJoystick()
    {
        var result = JoystickButtons.None;
        if (_axes[0] < -12_000) result |= JoystickButtons.Left;
        if (_axes[0] > 12_000) result |= JoystickButtons.Right;
        if (_axes[1] < -12_000) result |= JoystickButtons.Up;
        if (_axes[1] > 12_000) result |= JoystickButtons.Down;
        if ((_buttons & 1) != 0) result |= JoystickButtons.Fire;
        return result;
    }

    public byte Read()
    {
        byte value = 0;
        for (var button = 0; button < 4; button++)
            if ((_buttons & (1 << button)) == 0) value |= (byte)(1 << (button + 4));
        for (var axis = 0; axis < AxisCount; axis++)
            if (_remainingCycles[axis] > 0) value |= (byte)(1 << axis);
        return value;
    }

    public void Write(byte value)
    {
        _ = value;
        var fullScale = Math.Clamp(FullScalePulseMicroseconds, 100, 10_000);
        for (var axis = 0; axis < AxisCount; axis++)
        {
            var normalized = (_axes[axis] - (double)short.MinValue) / ushort.MaxValue;
            var microseconds = MinimumPulseMicroseconds + normalized * (fullScale - 24);
            _remainingCycles[axis] = (long)Math.Ceiling(microseconds * _clockHz / 1_000_000d);
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        for (var axis = 0; axis < AxisCount; axis++)
            _remainingCycles[axis] = Math.Max(0, _remainingCycles[axis] - cycles);
    }

    public void Reset()
    {
        Array.Clear(_axes);
        Array.Clear(_remainingCycles);
        _buttons = 0;
    }
}

public sealed record PcGamePortState(short[] Axes, long[] RemainingCycles, byte Buttons, int FullScalePulseMicroseconds);
