using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Nominal XT bus delays. CGA phase is sampled at instruction granularity.</summary>
// Release best of five: 1 M CGA reads 17.18 -> 19.41 ms, 0 B; Advance(6) x 5 M 155.47 -> 157.63 ms, 0 B.
internal sealed class PcBusTiming
{
    private const long CgaDotHz = 14_318_181;
    private readonly BoardTiming _configuration;
    private readonly long _cpuClockHz, _phasePeriod;
    private readonly bool _baseClock, _refresh;
    private readonly int _refreshClocks;
    private readonly string _cgaModel;
    private readonly double _average;
    private long _phase, _pending;
    private double _fraction;

    public PcBusTiming(BoardTiming configuration, long cpuClockHz)
    {
        _configuration = configuration;
        _cpuClockHz = cpuClockHz;
        _phasePeriod = checked(cpuClockHz * 16);
        _baseClock = cpuClockHz == PcMachine.ClockHz;
        _refresh = configuration.DramRefreshOrOff.Enabled;
        _refreshClocks = configuration.DramRefreshOrOff.StealClocks;
        _cgaModel = configuration.CgaWaitOrOff.Model;
        _average = configuration.CgaWaitOrOff.Average;
        if (_refreshClocks < 0 || !double.IsFinite(_average) || _average < 0 || _cgaModel is not ("off" or "average" or "slots"))
            throw new ArgumentException("Invalid PC bus timing configuration.", nameof(configuration));
    }

    public void Refresh()
    {
        if (_refresh) _pending += _refreshClocks;
    }

    public void CgaAccess()
    {
        if (_cgaModel == "off") return;
        if (_cgaModel == "average")
        {
            _fraction += _average;
            var wait = (long)_fraction;
            _fraction -= wait;
            _pending += wait;
            return;
        }

        // Wait one 8-dot hchar, then the next 16-dot lchar boundary.
        var phase = _baseClock ? (_phase + _pending % 16 * 3) & 15
            : ((_phase + _pending % _phasePeriod * CgaDotHz) % _phasePeriod) / _cpuClockHz;
        var dots = ((phase + 8) / 16 + 1) * 16 - phase;
        _pending += (dots * _cpuClockHz + CgaDotHz - 1) / CgaDotHz;
    }

    public long TakeStallCycles(long cpuCycles)
    {
        var pending = _pending;
        _pending = 0;
        if (_baseClock) _phase = (_phase + ((cpuCycles & 15) + (pending & 15)) * 3) & 15;
        else _phase = (_phase + ((cpuCycles % _phasePeriod + pending % _phasePeriod) % _phasePeriod) * CgaDotHz) % _phasePeriod;
        return pending;
    }

    public PcBusTimingState CaptureState() => new(_configuration, _phase, _pending, _fraction);

    public void ValidateState(PcBusTimingState state)
    {
        if (state.Configuration != _configuration || state.Phase < 0 || state.Phase >= (_baseClock ? 16 : _phasePeriod)
            || state.Pending < 0 || !double.IsFinite(state.Fraction) || state.Fraction is < 0 or >= 1)
            throw new InvalidDataException("Invalid PC bus timing state.");
    }

    public void RestoreState(PcBusTimingState state) => (_phase, _pending, _fraction) = (state.Phase, state.Pending, state.Fraction);
    public void Reset() => (_phase, _pending, _fraction) = (0, 0, 0);
}

public sealed record PcBusTimingState(BoardTiming Configuration, long Phase, long Pending, double Fraction);
