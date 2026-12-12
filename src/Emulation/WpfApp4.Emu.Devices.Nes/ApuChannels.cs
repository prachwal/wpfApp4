using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>Constant tables of the 2A03 APU (nesdev wiki "APU Length Counter", "APU Pulse", "APU Triangle", "APU Noise").</summary>
public static class ApuTables
{
    /// <summary>Length counter load values for the 5-bit index written to $4003, $4007, $400B and $400F.</summary>
    public static readonly byte[] LengthTable =
        [10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14, 12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30];

    /// <summary>Pulse duty sequences, 8 steps per duty: 12.5%, 25%, 50% and 25% negated (flattened: duty * 8 + step).</summary>
    public static readonly byte[] DutySequences =
    [
        0, 1, 0, 0, 0, 0, 0, 0,
        0, 1, 1, 0, 0, 0, 0, 0,
        0, 1, 1, 1, 1, 0, 0, 0,
        1, 0, 0, 1, 1, 1, 1, 1,
    ];

    /// <summary>Triangle output for the 32 sequencer steps: 15 down to 0, then 0 up to 15.</summary>
    public static readonly byte[] TriangleSequence =
        [15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    /// <summary>Noise timer periods in CPU cycles, NTSC (2A03) and Dendy.</summary>
    public static readonly ushort[] NoisePeriodsNtsc = [4, 8, 16, 32, 64, 96, 128, 160, 202, 254, 380, 508, 762, 1016, 2034, 4068];

    /// <summary>Noise timer periods in CPU cycles, PAL (2A07).</summary>
    public static readonly ushort[] NoisePeriodsPal = [4, 8, 14, 30, 60, 88, 118, 148, 188, 236, 354, 472, 708, 944, 1890, 3778];

    /// <summary>DMC timer periods in CPU cycles, NTSC (2A03) and Dendy (nesdev "APU DMC").</summary>
    public static readonly ushort[] DmcRatesNtsc = [428, 380, 340, 320, 286, 254, 226, 214, 190, 160, 142, 128, 106, 84, 72, 54];

    /// <summary>DMC timer periods in CPU cycles, PAL (2A07).</summary>
    public static readonly ushort[] DmcRatesPal = [398, 354, 316, 298, 276, 236, 210, 198, 176, 148, 132, 118, 98, 78, 66, 50];
}

/// <summary>
/// What pulse, triangle and noise share: the length counter and (pulse, noise) the envelope.
/// A write to the halt bit or to the length load takes effect at the end of the cycle it was written in, after the frame
/// counter had its say in that cycle: a write on the cycle of a length clock changes the halt bit one cycle late, and a
/// reload on that cycle is dropped when the counter was not zero (blargg "10.len_halt_timing", "11.len_reload_timing";
/// nesdev "APU Length Counter").
/// </summary>
public abstract class ApuChannel
{
    private bool _halt;
    private bool _newHalt;
    private byte _reloadValue;
    private byte _previousLength;
    private bool _envelopeStart;
    private bool _constantVolume;
    private byte _volume;
    private byte _envelopeDivider;
    private byte _envelopeDecay;

    protected byte Length { get; private set; }

    /// <summary>Current value of the length counter.</summary>
    public int LengthCounter => Length;

    /// <summary>Length counter enable flag ($4015 bit).</summary>
    public bool Enabled { get; private set; }

    /// <summary>Current output level of the envelope unit: the constant volume or the decay counter.</summary>
    public int EnvelopeVolume => _constantVolume ? _volume : _envelopeDecay;

    public void SetEnabled(bool enabled)
    {
        Enabled = enabled;
        if (!enabled)
        {
            Length = 0;
        }
    }

    /// <summary>Reset of the triangle: the enable flag clears, the length counter keeps its value (apu_reset len_ctrs_enabled).</summary>
    public void DisableKeepingLength() => Enabled = false;

    protected void SetHaltFlag(bool halt) => _newHalt = halt;

    protected void SetEnvelope(byte value)
    {
        _constantVolume = (value & 0x10) != 0;
        _volume = (byte)(value & 0x0F);
    }

    protected void StartEnvelope() => _envelopeStart = true;

    protected void LoadLength(int index)
    {
        if (Enabled)
        {
            _reloadValue = ApuTables.LengthTable[index];
            _previousLength = Length;
        }
    }

    /// <summary>Half frame clock.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClockLength()
    {
        if (Length > 0 && !_halt)
        {
            Length--;
        }
    }

    /// <summary>Quarter frame clock of the envelope unit (nesdev "APU Envelope"); the loop flag is the length halt bit.</summary>
    public void ClockEnvelope()
    {
        if (_envelopeStart)
        {
            _envelopeStart = false;
            _envelopeDecay = 15;
            _envelopeDivider = _volume;
        }
        else if (_envelopeDivider == 0)
        {
            _envelopeDivider = _volume;
            if (_envelopeDecay > 0)
            {
                _envelopeDecay--;
            }
            else if (_halt)
            {
                _envelopeDecay = 15;
            }
        }
        else
        {
            _envelopeDivider--;
        }
    }

    /// <summary>End of every cycle in which a register was written: applies the pending length reload and halt bit.</summary>
    public void EndCycle()
    {
        if (_reloadValue != 0)
        {
            if (Length == _previousLength)
            {
                Length = _reloadValue;
            }

            _reloadValue = 0;
        }

        _halt = _newHalt;
    }

    /// <summary>The halt flag in force (applied after the clocks of the cycle it was written in).</summary>
    public bool Halted => _halt;

    /// <summary>Length counter, halt, envelope and enable state shared by every channel (save state).</summary>
    protected void SyncBase(NesStateIo io)
    {
        io.Sync(ref _halt);
        io.Sync(ref _newHalt);
        io.Sync(ref _reloadValue);
        io.Sync(ref _previousLength);
        io.Sync(ref _envelopeStart);
        io.Sync(ref _constantVolume);
        io.Sync(ref _volume);
        io.Sync(ref _envelopeDivider);
        io.Sync(ref _envelopeDecay);
        byte length = Length;
        io.Sync(ref length);
        Length = length;
        bool enabled = Enabled;
        io.Sync(ref enabled);
        Enabled = enabled;
    }
}

/// <summary>Pulse channel with sweep ($4000-$4003 and $4004-$4007; nesdev "APU Pulse", "APU Sweep").</summary>
public sealed class PulseChannel : ApuChannel
{
    private readonly bool _isPulse1;
    private int _duty;
    private int _dutyPosition;
    private int _period;
    private int _timer;
    private bool _sweepEnabled;
    private bool _sweepNegate;
    private bool _sweepReload;
    private int _sweepPeriod;
    private int _sweepShift;
    private int _sweepDivider;
    private bool _sweepMuted = true;
    private int _sweepTarget;

    /// <param name="isPulse1">Pulse 1 negates the sweep with the ones' complement, pulse 2 with the two's complement.</param>
    public PulseChannel(bool isPulse1)
    {
        _isPulse1 = isPulse1;
    }

    /// <summary>The 11-bit timer period.</summary>
    public int Period => _period;

    /// <summary>Saves or loads the whole channel state.</summary>
    public void SyncState(NesStateIo io)
    {
        SyncBase(io);
        io.Sync(ref _duty);
        io.Sync(ref _dutyPosition);
        io.Sync(ref _period);
        io.Sync(ref _timer);
        io.Sync(ref _sweepEnabled);
        io.Sync(ref _sweepNegate);
        io.Sync(ref _sweepReload);
        io.Sync(ref _sweepPeriod);
        io.Sync(ref _sweepShift);
        io.Sync(ref _sweepDivider);
        io.Sync(ref _sweepMuted);
        io.Sync(ref _sweepTarget);
    }

    /// <summary>Position in the duty sequence (0-7); the sequencer counts down and a $4003 write sets it to 0.</summary>
    public int DutyPosition => _dutyPosition;

    public void WriteRegister(int register, byte value)
    {
        switch (register)
        {
            case 0:
                _duty = value >> 6;
                SetHaltFlag((value & 0x20) != 0);
                SetEnvelope(value);
                break;
            case 1:
                _sweepEnabled = (value & 0x80) != 0;
                _sweepPeriod = (value >> 4) & 7;
                _sweepNegate = (value & 0x08) != 0;
                _sweepShift = value & 7;
                _sweepReload = true;
                UpdateSweepTarget();
                break;
            case 2:
                _period = (_period & 0x700) | value;
                UpdateSweepTarget();
                break;
            default:
                _period = (_period & 0x0FF) | ((value & 7) << 8);
                LoadLength(value >> 3);
                _dutyPosition = 0; // the timer itself is not reset
                StartEnvelope();
                UpdateSweepTarget();
                break;
        }
    }

    /// <summary>Sweep target and the mute it implies: period below 8, or a target above $7FF (also with the sweep disabled).</summary>
    private void UpdateSweepTarget()
    {
        int change = _period >> _sweepShift;
        int target = _sweepNegate ? _period - change - (_isPulse1 ? 1 : 0) : _period + change;
        _sweepTarget = target;
        _sweepMuted = _period < 8 || target > 0x7FF;
    }

    /// <summary>Called on every second CPU cycle (the pulse timer runs at half the CPU rate).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClockTimer()
    {
        if (_timer == 0)
        {
            _timer = _period;
            _dutyPosition = (_dutyPosition - 1) & 7;
        }
        else
        {
            _timer--;
        }
    }

    /// <summary>Half frame clock of the sweep unit.</summary>
    public void ClockSweep()
    {
        bool update = _sweepDivider == 0 && _sweepEnabled && _sweepShift != 0 && !_sweepMuted;
        if (update)
        {
            _period = _sweepTarget;
            UpdateSweepTarget();
        }

        if (_sweepDivider == 0 || _sweepReload)
        {
            _sweepDivider = _sweepPeriod;
            _sweepReload = false;
        }
        else
        {
            _sweepDivider--;
        }
    }

    /// <summary>Channel output 0-15.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Output()
    {
        if (LengthCounter == 0 || _sweepMuted || ApuTables.DutySequences[(_duty << 3) | _dutyPosition] == 0)
        {
            return 0;
        }

        return EnvelopeVolume;
    }
}

/// <summary>Triangle channel ($4008-$400B; nesdev "APU Triangle").</summary>
public sealed class TriangleChannel : ApuChannel
{
    private bool _control;
    private bool _linearReloadFlag;
    private int _linearReloadValue;
    private int _linearCounter;
    private int _period;
    private int _timer;
    // Power up: the DAC rests at 0 (blargg apu_mixer readme: a freshly powered triangle does not interfere), which is step 15 of the sequence.
    private int _sequencePosition = 15;

    public int LinearCounter => _linearCounter;

    public int SequencePosition => _sequencePosition;

    /// <summary>Saves or loads the whole channel state.</summary>
    public void SyncState(NesStateIo io)
    {
        SyncBase(io);
        io.Sync(ref _control);
        io.Sync(ref _linearReloadFlag);
        io.Sync(ref _linearReloadValue);
        io.Sync(ref _linearCounter);
        io.Sync(ref _period);
        io.Sync(ref _timer);
        io.Sync(ref _sequencePosition);
    }

    public void WriteRegister(int register, byte value)
    {
        switch (register)
        {
            case 0:
                _control = (value & 0x80) != 0;
                _linearReloadValue = value & 0x7F;
                SetHaltFlag(_control);
                break;
            case 2:
                _period = (_period & 0x700) | value;
                break;
            case 3:
                _period = (_period & 0x0FF) | ((value & 7) << 8);
                LoadLength(value >> 3);
                _linearReloadFlag = true;
                break;
        }
    }

    /// <summary>Quarter frame clock of the linear counter.</summary>
    public void ClockLinear()
    {
        if (_linearReloadFlag)
        {
            _linearCounter = _linearReloadValue;
        }
        else if (_linearCounter > 0)
        {
            _linearCounter--;
        }

        if (!_control)
        {
            _linearReloadFlag = false;
        }
    }

    /// <summary>
    /// Called on every CPU cycle. The sequencer only advances while both the length and the linear counter are non-zero; with
    /// a period of 0 or 1 it runs at an ultrasonic rate and the channel outputs the fast alternation as the hardware does
    /// (the averaging to the host rate belongs to the resampler).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClockTimer()
    {
        if (_timer == 0)
        {
            _timer = _period;
            if (LengthCounter > 0 && _linearCounter > 0)
            {
                _sequencePosition = (_sequencePosition + 1) & 31;
            }
        }
        else
        {
            _timer--;
        }
    }

    /// <summary>Channel output 0-15; the DAC keeps its last level while the sequencer is stopped.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Output() => ApuTables.TriangleSequence[_sequencePosition];
}

/// <summary>Noise channel ($400C-$400F; nesdev "APU Noise").</summary>
public sealed class NoiseChannel : ApuChannel
{
    private readonly ushort[] _periods;
    private int _timer;
    private int _reload;
    private bool _shortMode;
    private int _shiftRegister = 1;

    public NoiseChannel(ushort[] periods)
    {
        _periods = periods;
        _reload = (periods[0] >> 1) - 1;
    }

    /// <summary>The 15-bit linear feedback shift register (1 at power up).</summary>
    public int ShiftRegister => _shiftRegister;

    /// <summary>Saves or loads the whole channel state (the period table follows the region and is not state).</summary>
    public void SyncState(NesStateIo io)
    {
        SyncBase(io);
        io.Sync(ref _timer);
        io.Sync(ref _reload);
        io.Sync(ref _shortMode);
        io.Sync(ref _shiftRegister);
    }

    public void WriteRegister(int register, byte value)
    {
        switch (register)
        {
            case 0:
                SetHaltFlag((value & 0x20) != 0);
                SetEnvelope(value);
                break;
            case 2:
                _shortMode = (value & 0x80) != 0;
                // The table is in CPU cycles; this timer runs on APU cycles (every second CPU cycle) and reloads with period / 2 - 1.
                _reload = (_periods[value & 0x0F] >> 1) - 1;
                break;
            case 3:
                LoadLength(value >> 3);
                StartEnvelope();
                break;
        }
    }

    /// <summary>Called on every second CPU cycle.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClockTimer()
    {
        if (_timer == 0)
        {
            _timer = _reload;
            int feedback = (_shiftRegister ^ (_shiftRegister >> (_shortMode ? 6 : 1))) & 1;
            _shiftRegister = (_shiftRegister >> 1) | (feedback << 14);
        }
        else
        {
            _timer--;
        }
    }

    /// <summary>Channel output 0-15: silent while bit 0 of the shift register is set.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Output() => (_shiftRegister & 1) != 0 || LengthCounter == 0 ? 0 : EnvelopeVolume;
}
