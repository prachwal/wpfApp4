using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000RtcState(long ClockTicks, int Weekday, bool Running, bool AlarmEnabled, bool TwentyFourHour,
    int Bank, long CycleRemainder, byte[] Bank1);

/// <summary>Source-backed RP5C15 time/date subset. Alarm outputs and clock-out pins are not modeled.</summary>
public sealed class X68000Rtc
{
    private readonly int _clockHz;
    private readonly byte[] _bank1 = new byte[16];
    private DateTime _clock = new(1980, 1, 1);
    private int _weekday = 2;
    private int _bank;
    private long _cycleRemainder;
    private bool _running = true;
    private bool _alarmEnabled;
    private bool _twentyFourHour = true;

    public X68000Rtc(int clockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
        Reset();
    }

    public byte Read(uint offset)
    {
        if ((offset & 1) == 0) return 0xFF;
        int register = (int)((offset & 0x1F) >> 1);
        if (register is 14 or 15) return 0;
        if (register == 13) return (byte)(_bank | (_alarmEnabled ? 0x04 : 0) | (_running ? 0x08 : 0));
        if (_bank != 0) return (byte)(_bank1[register] & 0x0F);

        return register switch
        {
            0 => (byte)(_clock.Second % 10),
            1 => (byte)(_clock.Second / 10),
            2 => (byte)(_clock.Minute % 10),
            3 => (byte)(_clock.Minute / 10),
            4 => (byte)(HourValue() % 10),
            5 => (byte)(HourValue() / 10),
            6 => (byte)_weekday,
            7 => (byte)(_clock.Day % 10),
            8 => (byte)(_clock.Day / 10),
            9 => (byte)(_clock.Month % 10),
            10 => (byte)(_clock.Month / 10),
            11 => (byte)((_clock.Year - 1980) % 10),
            12 => (byte)((_clock.Year - 1980) / 10 % 10),
            _ => 0
        };
    }

    public void Write(uint offset, byte value)
    {
        if ((offset & 1) == 0) return;
        int register = (int)((offset & 0x1F) >> 1);
        value &= 0x0F;
        if (register == 13)
        {
            _bank = value & 1;
            _alarmEnabled = (value & 4) != 0;
            _running = (value & 8) != 0;
            return;
        }
        if (register == 14) return; // The chip's test register is not needed by X68000 software.
        if (register == 15)
        {
            if ((value & 2) != 0) _cycleRemainder = 0;
            if ((value & 1) != 0) Array.Fill(_bank1, (byte)0x0F); // Reset alarm registers to don't-care.
            return;
        }
        if (_bank != 0)
        {
            if (register == 10) _twentyFourHour = (value & 1) != 0;
            if (register is 2 or 3 or 4 or 5 or 6 or 7 or 8 or 10) _bank1[register] = value;
            return;
        }

        switch (register)
        {
            case 0: SetTime(second: value); break;
            case 1: SetTime(second: Math.Min(5, (int)value) * 10 + _clock.Second % 10); break;
            case 2: SetTime(minute: value); break;
            case 3: SetTime(minute: Math.Min(5, (int)value) * 10 + _clock.Minute % 10); break;
            case 4: SetHour(value, HourValue() / 10); break;
            case 5: SetHour(HourValue() % 10, value); break;
            case 6: _weekday = value % 7; break;
            case 7: SetDate(day: Math.Max(1, value + (_clock.Day / 10) * 10)); break;
            case 8: SetDate(day: Math.Max(1, Math.Min(3, (int)value) * 10 + _clock.Day % 10)); break;
            case 9: SetDate(month: Math.Max(1, value + (_clock.Month / 10) * 10)); break;
            case 10: SetDate(month: Math.Max(1, Math.Min(1, (int)value) * 10 + _clock.Month % 10)); break;
            case 11: SetDate(year: 1980 + (_clock.Year - 1980) / 10 % 10 * 10 + Math.Min(9, (int)value)); break;
            case 12: SetDate(year: 1980 + Math.Min(9, (int)value) * 10 + (_clock.Year - 1980) % 10); break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(long cycles)
    {
        if (!_running || cycles <= 0) return;
        long accumulated = _cycleRemainder + cycles;
        if (accumulated < _clockHz) { _cycleRemainder = accumulated; return; }
        AdvanceWholeSeconds(accumulated);
    }

    private void AdvanceWholeSeconds(long accumulated)
    {
        long seconds = accumulated / _clockHz;
        _cycleRemainder = accumulated % _clockHz;
        DateTime previous = _clock;
        _clock = _clock.AddSeconds(seconds);
        int elapsedDays = (_clock.Date - previous.Date).Days;
        _weekday = (int)((_weekday + elapsedDays) % 7);
        _bank1[11] = (byte)((_clock.Year - 1980) & 3);
    }

    public void Reset()
    {
        _clock = new DateTime(1980, 1, 1);
        _weekday = 2;
        _bank = 0;
        _cycleRemainder = 0;
        _running = true;
        _alarmEnabled = false;
        _twentyFourHour = true;
        Array.Fill(_bank1, (byte)0x0F);
        _bank1[0] = 0; _bank1[1] = 0; _bank1[10] = 1; _bank1[11] = 0;
    }

    public X68000RtcState Capture() => new(_clock.Ticks, _weekday, _running, _alarmEnabled, _twentyFourHour, _bank, _cycleRemainder, (byte[])_bank1.Clone());

    public void Restore(X68000RtcState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ClockTicks < DateTime.MinValue.Ticks || state.ClockTicks > DateTime.MaxValue.Ticks || state.Weekday is < 0 or > 6 || state.Bank is < 0 or > 1 || state.CycleRemainder < 0 || state.CycleRemainder >= _clockHz || state.Bank1 is not { Length: 16 })
            throw new ArgumentException("Invalid X68000 RTC snapshot.", nameof(state));
        _clock = new DateTime(state.ClockTicks);
        _weekday = state.Weekday; _running = state.Running; _alarmEnabled = state.AlarmEnabled; _twentyFourHour = state.TwentyFourHour;
        _bank = state.Bank; _cycleRemainder = state.CycleRemainder; state.Bank1.CopyTo(_bank1, 0);
    }

    private int HourValue() => _twentyFourHour ? _clock.Hour : _clock.Hour % 12 + (_clock.Hour >= 12 ? 20 : 0);
    private void SetTime(int? second = null, int? minute = null)
    {
        _clock = new DateTime(_clock.Year, _clock.Month, _clock.Day, _clock.Hour, Math.Clamp(minute ?? _clock.Minute, 0, 59), Math.Clamp(second ?? _clock.Second, 0, 59));
    }
    private void SetHour(int ones, int tens)
    {
        int high = Math.Clamp(tens, 0, _twentyFourHour ? 2 : 3);
        int hour = high * 10 + Math.Clamp(ones, 0, 9);
        if (_twentyFourHour) hour = Math.Min(23, hour);
        else
        {
            int pm = high & 2;
            hour = (high & 1) * 10 + Math.Clamp(ones, 0, 9);
            hour = Math.Min(11, hour) + (pm != 0 ? 12 : 0);
        }
        _clock = new DateTime(_clock.Year, _clock.Month, _clock.Day, hour, _clock.Minute, _clock.Second);
    }
    private void SetDate(int? year = null, int? month = null, int? day = null)
    {
        DateTime previous = _clock;
        int y = Math.Clamp(year ?? _clock.Year, 1980, 2079);
        int m = Math.Clamp(month ?? _clock.Month, 1, 12);
        int d = Math.Clamp(day ?? _clock.Day, 1, DateTime.DaysInMonth(y, m));
        _clock = new DateTime(y, m, d, _clock.Hour, _clock.Minute, _clock.Second);
        _weekday = ((_weekday + (_clock.Date - previous.Date).Days) % 7 + 7) % 7;
        _bank1[11] = (byte)((y - 1980) & 3);
    }
}
