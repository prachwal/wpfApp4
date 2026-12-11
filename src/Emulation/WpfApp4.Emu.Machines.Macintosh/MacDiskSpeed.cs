namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>
/// Spindle speed of the 400K drive: the ROM writes a pulse width into the low byte of every sound-buffer word (one per scanline)
/// and the drive turns the pulses into a speed. Duty 9.4% gives 342.5 rpm and 91% gives 702.5 rpm, linear between (Apple data as
/// used by MAME mac128.cpp <c>pwm_push</c>, secondary source). A value counts after two equal results in a row. The firmware
/// calibrates itself by reading the tachometer at two settings, so a constant speed makes it divide by zero.
/// </summary>
public sealed class MacDiskSpeed
{
    public const double IdleRpm = 302.5; // speed at 0% duty
    private static readonly byte[] ValueToLength =
    [
         0,  1, 59,  2, 60, 40, 54,  3, 61, 32, 49, 41, 55, 19, 35,  4,
        62, 52, 30, 33, 50, 12, 14, 42, 56, 16, 27, 20, 36, 23, 44,  5,
        63, 58, 39, 53, 31, 48, 18, 34, 51, 29, 11, 13, 15, 26, 22, 43,
        57, 38, 47, 17, 28, 10, 25, 21, 37, 46,  9, 24, 45,  8,  7,  6,
    ];
    private int _total, _ones;
    private double _previous = IdleRpm, _current = IdleRpm;

    /// <summary>Feeds one pulse word; returns true and the new speed when it changed.</summary>
    public bool Push(byte data, out double rpm)
    {
        rpm = _current;
        _ones += ValueToLength[data & 0x3F];
        if (++_total < 100) return false;
        int index = Math.Clamp(_ones / (_total / 10) - 11, 0, 399);
        double duty = index / 419.0;
        double next = (duty - 0.094) * (702.5 - 342.5) / (0.91 - 0.094) + 342.5;
        bool changed = next == _current && _current != _previous;
        _previous = _current; _current = next; _ones = 0; _total = 0;
        rpm = next;
        return changed;
    }

    public void Reset() { _total = 0; _ones = 0; _previous = IdleRpm; _current = IdleRpm; }
}
