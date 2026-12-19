namespace WpfApp4.Emu.Machines.X68000;

/// <summary>Snapshot of the deterministic YM2151 subset and its pending output samples.</summary>
public sealed record X68000OpmSnapshot(byte[] Registers, uint[] Phases, uint[] PhaseSteps, bool[] Keyed,
    short[] Samples, int SampleHead, int SampleCount, long SampleRemainder, byte Address = 0,
    uint[]? OperatorPhases = null, int[]? Envelopes = null, byte[]? EnvelopeStages = null,
    byte[]? KeyMasks = null, int[]? Feedback = null, long TimerA = 0, long TimerB = 0, byte Status = 0,
    uint LfoCounter = 0, uint NoiseLfsr = 0, int NoiseCounter = 0, int NoiseState = 0,
    int ModulationRemainder = 0, byte AmDepth = 0, byte PmDepth = 0, long BusyClocksRemaining = 0,
    long TimerAPeriod = 0, long TimerBPeriod = 0, short[]? RightSamples = null);

/// <summary>
/// Allocation-free, approximate YM2151 output for X68000. Models operator modulation, envelopes,
/// channel routing and timers. Noise and full chip-level accuracy remain incomplete.
/// </summary>
public sealed class X68000Opm
{
    public const uint AddressPort = 0x00E9_0001;
    public const uint DataPort = 0x00E9_0003;
    public const int MasterClockHz = 4_000_000;
    public const int SampleRate = 44_100;
    private const int CpuClockHz = X68000Profile.CpuCyclesPerFrameNumerator;
    private const int SampleBufferCapacity = 65_536;
    private const int SampleBufferMask = SampleBufferCapacity - 1;
    private const int SineTableBits = 11;
    private const int SineTableSize = 1 << SineTableBits;
    private static readonly short[] Sine = CreateSineTable();
    private static readonly int[] AttenuationGains = CreateAttenuationGains();
    private static readonly uint[] PitchRatios = CreatePitchRatios();
    private static readonly uint[,] NoisePowers = CreateNoisePowers();
    private const int PitchRatioLimit = 1800;
    private static readonly int[] Detune2Cents = [0, 600, 781, 950];
    private static readonly int[] DetuneCents = [0, 3, 7, 10, 0, -3, -7, -10];
    private readonly byte[] _registers = new byte[256];
    private readonly uint[] _phases = new uint[8];
    private readonly uint[] _phaseSteps = new uint[8];
    private readonly bool[] _keyed = new bool[8];
    private readonly bool[] _activeChannels = new bool[8];
    private readonly int[] _amplitudes = new int[8];
    private readonly uint[] _operatorPhases = new uint[32];
    private readonly int[] _envelopes = new int[32];
    private readonly byte[] _stages = new byte[32];
    private readonly byte[] _keyMasks = new byte[8];
    private readonly int[] _feedback = new int[8];
    private long _timerA, _timerB;
    private long _timerAPeriod, _timerBPeriod;
    private long _busyClocksRemaining;
    private byte _status;
    private readonly short[] _samples = new short[SampleBufferCapacity];
    private readonly short[] _rightSamples = new short[SampleBufferCapacity];
    private byte _address;
    private int _sampleHead;
    private int _sampleCount;
    private int _activeChannelCount;
    private long _sampleRemainder;
    private uint _lfoCounter, _noiseLfsr;
    private int _noiseCounter, _noiseState, _modulationRemainder, _lfoAm, _lfoPm;
    private byte _amDepth, _pmDepth;

    public X68000Opm() => Reset();

    public void WriteAddress(byte value) => _address = value;

    public void WriteData(byte value)
    {
        // YM2151 holds BUSY for 32 prescaled clocks after a data write.
        _busyClocksRemaining = 64L * CpuClockHz;
        byte address = _address;
        byte previous = _registers[address];
        _registers[address] = value;
        if (address == 0x08)
        {
            int channel = value & 7;
            byte mask = (byte)((value >> 3) & 15);
            byte prior = _keyMasks[channel];
            _keyMasks[channel] = mask;
            for (int op = 0; op < 4; op++)
            {
                // Key-on order is M1, C1, M2, C2. Register banks are M1, M2, C1, C2.
                // https://github.com/aaronsgiles/ymfm/blob/main/src/ymfm_opm.cpp
                int bank = op == 1 ? 2 : op == 2 ? 1 : op;
                int index = channel + bank * 8;
                if ((mask & (1 << op)) != 0 && (prior & (1 << op)) == 0)
                { _operatorPhases[index] = 0; _envelopes[index] = 1023; _stages[index] = 1; }
                else if ((mask & (1 << op)) == 0 && (prior & (1 << op)) != 0) _stages[index] = 4;
            }
            bool keyed = mask != 0;
            _keyed[channel] = keyed;
            if (keyed) _phases[channel] = 0;
            RecalculateChannel(channel, recalculatePitch: keyed && _phaseSteps[channel] == 0);
        }
        else if (address == 0x19)
        {
            if ((value & 0x80) != 0) _pmDepth = (byte)(value & 0x7F);
            else _amDepth = (byte)(value & 0x7F);
        }
        else if (address == 0x01 && (value & 2) != 0) _lfoCounter = 0;
        else if (address == 0x14)
        {
            if ((value & 0x10) != 0) _status &= 0xFE;
            if ((value & 0x20) != 0) _status &= 0xFD;
            if ((value & 1) != 0 && (previous & 1) == 0) { _timerA = 0; _timerAPeriod = TimerAPeriod(); }
            if ((value & 2) != 0 && (previous & 2) == 0) { _timerB = 0; _timerBPeriod = TimerBPeriod(); }
        }
        else if (address is >= 0x20 and <= 0x27 || address is >= 0x28 and <= 0x2F || address is >= 0x30 and <= 0x37 || address is >= 0x60 and <= 0x7F)
        {
            int channel = address & 7;
            RecalculateChannel(channel, recalculatePitch: address is >= 0x28 and <= 0x37);
        }
    }

    public byte ReadStatus() => (byte)(_status | (_busyClocksRemaining > 0 ? 0x80 : 0));
    public bool AdpcmHalfClock => (_registers[0x1B] & 0x80) != 0;
    public bool Irq => ((_status & 1) != 0 && (_registers[0x14] & 4) != 0) ||
        ((_status & 2) != 0 && (_registers[0x14] & 8) != 0);

    // perf-reviewed 2026-12-19: Release 8 channels, triangle LFO, 0.1 s best of 5:
    // 5.32 -> 5.39 ms with stereo routing, 0 B.
    public void Advance(long cpuCycles)
    {
        if (cpuCycles <= 0) return;
        _busyClocksRemaining = cpuCycles >= (_busyClocksRemaining + MasterClockHz - 1) / MasterClockHz
            ? 0 : _busyClocksRemaining - cpuCycles * MasterClockHz;
        AdvanceTimers(cpuCycles);
        _sampleRemainder += cpuCycles * SampleRate;
        long samplesDue = _sampleRemainder / CpuClockHz;
        _sampleRemainder %= CpuClockHz;
        if (samplesDue == 0) return;
        if (_activeChannelCount == 0)
        {
            ClockModulation(samplesDue);
            PushSilence(samplesDue);
            return;
        }

        if (samplesDue > SampleBufferCapacity)
        {
            long skipped = samplesDue - SampleBufferCapacity;
            ClockModulation(skipped);
            for (int channel = 0; channel < 8; channel++)
                if (_activeChannels[channel]) _phases[channel] = unchecked(_phases[channel] + _phaseSteps[channel] * (uint)skipped);
            samplesDue = SampleBufferCapacity;
            _sampleHead = 0;
            _sampleCount = 0;
        }

        for (long sampleIndex = 0; sampleIndex < samplesDue; sampleIndex++)
        {
            ClockModulation(1);
            int left = 0, right = 0;
            for (int channel = 0; channel < 8; channel++)
            {
                if (!_activeChannels[channel]) continue;
                int sample = RenderChannel(channel);
                int route = _registers[0x20 + channel];
                if ((route & 0x40) != 0) left += sample;
                if ((route & 0x80) != 0) right += sample;
            }
            PushSample((short)Math.Clamp(left, short.MinValue, short.MaxValue),
                (short)Math.Clamp(right, short.MinValue, short.MaxValue));
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        int count = Math.Min(destination.Length, _sampleCount);
        for (int i = 0; i < count; i++)
        {
            int index = (_sampleHead + i) & SampleBufferMask;
            destination[i] = (short)((_samples[index] + _rightSamples[index]) / 2);
        }
        _sampleHead = (_sampleHead + count) & SampleBufferMask;
        _sampleCount -= count;
        return count;
    }

    public int ReadStereoSamples(Span<short> interleaved)
    {
        int count = Math.Min(interleaved.Length / 2, _sampleCount);
        for (int i = 0; i < count; i++)
        {
            int index = (_sampleHead + i) & SampleBufferMask;
            interleaved[i * 2] = _samples[index];
            interleaved[i * 2 + 1] = _rightSamples[index];
        }
        _sampleHead = (_sampleHead + count) & SampleBufferMask;
        _sampleCount -= count;
        return count;
    }

    public void Reset()
    {
        Array.Clear(_registers);
        for (int channel = 0; channel < 8; channel++) _registers[0x20 + channel] = 0xC0;
        Array.Clear(_phases);
        Array.Clear(_phaseSteps);
        Array.Clear(_keyed);
        Array.Clear(_activeChannels);
        Array.Clear(_amplitudes);
        Array.Clear(_operatorPhases); Array.Clear(_envelopes); Array.Clear(_stages); Array.Clear(_keyMasks); Array.Clear(_feedback);
        _timerA = _timerB = _busyClocksRemaining = 0; _status = 0;
        _timerAPeriod = _timerBPeriod = 0;
        _address = 0;
        _sampleHead = 0;
        _sampleCount = 0;
        _activeChannelCount = 0;
        _sampleRemainder = 0;
        _lfoCounter = _noiseLfsr = 0;
        _noiseCounter = _noiseState = _modulationRemainder = _lfoAm = _lfoPm = 0;
        _amDepth = _pmDepth = 0;
    }

    public X68000OpmSnapshot Capture() => new((byte[])_registers.Clone(), (uint[])_phases.Clone(),
        (uint[])_phaseSteps.Clone(), (bool[])_keyed.Clone(), (short[])_samples.Clone(), _sampleHead, _sampleCount, _sampleRemainder,
        _address, (uint[])_operatorPhases.Clone(), (int[])_envelopes.Clone(), (byte[])_stages.Clone(), (byte[])_keyMasks.Clone(),
        (int[])_feedback.Clone(), _timerA, _timerB, _status, _lfoCounter, _noiseLfsr, _noiseCounter,
        _noiseState, _modulationRemainder, _amDepth, _pmDepth, _busyClocksRemaining, _timerAPeriod, _timerBPeriod,
        (short[])_rightSamples.Clone());

    public void Restore(X68000OpmSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Registers.Length != _registers.Length || snapshot.Phases.Length != _phases.Length ||
            snapshot.PhaseSteps.Length != _phaseSteps.Length || snapshot.Keyed.Length != _keyed.Length ||
            snapshot.Samples.Length != SampleBufferCapacity || (snapshot.RightSamples is not null && snapshot.RightSamples.Length != SampleBufferCapacity) || (uint)snapshot.SampleHead >= SampleBufferCapacity ||
            (uint)snapshot.SampleCount > SampleBufferCapacity || snapshot.SampleRemainder < 0 || snapshot.SampleRemainder >= CpuClockHz
            || snapshot.NoiseLfsr > 0x3FFFF || snapshot.NoiseCounter is < 0 or > 32 || snapshot.NoiseState is < 0 or > 1
            || snapshot.ModulationRemainder is < 0 or >= 64 * SampleRate || snapshot.AmDepth > 127 || snapshot.PmDepth > 127
            || snapshot.BusyClocksRemaining is < 0 or > 64L * CpuClockHz
            || snapshot.TimerAPeriod is < 0 or > 1024L * 64 * CpuClockHz
            || snapshot.TimerBPeriod is < 0 or > 256L * 1024 * CpuClockHz)
            throw new ArgumentException("Invalid YM2151 snapshot.", nameof(snapshot));
        snapshot.Registers.CopyTo(_registers, 0);
        snapshot.Phases.CopyTo(_phases, 0);
        snapshot.PhaseSteps.CopyTo(_phaseSteps, 0);
        snapshot.Keyed.CopyTo(_keyed, 0);
        snapshot.Samples.CopyTo(_samples, 0);
        (snapshot.RightSamples ?? snapshot.Samples).CopyTo(_rightSamples, 0);
        _sampleHead = snapshot.SampleHead;
        _sampleCount = snapshot.SampleCount;
        _sampleRemainder = snapshot.SampleRemainder;
        _address = snapshot.Address; _timerA = snapshot.TimerA; _timerB = snapshot.TimerB; _status = snapshot.Status;
        _busyClocksRemaining = snapshot.BusyClocksRemaining;
        _timerAPeriod = snapshot.TimerAPeriod != 0 ? snapshot.TimerAPeriod : TimerAPeriod();
        _timerBPeriod = snapshot.TimerBPeriod != 0 ? snapshot.TimerBPeriod : TimerBPeriod();
        _lfoCounter = snapshot.LfoCounter; _noiseLfsr = snapshot.NoiseLfsr;
        _noiseCounter = snapshot.NoiseCounter; _noiseState = snapshot.NoiseState;
        _modulationRemainder = snapshot.ModulationRemainder; _amDepth = snapshot.AmDepth; _pmDepth = snapshot.PmDepth;
        RestoreArray(snapshot.OperatorPhases, _operatorPhases); RestoreArray(snapshot.Envelopes, _envelopes);
        RestoreArray(snapshot.EnvelopeStages, _stages); RestoreArray(snapshot.KeyMasks, _keyMasks); RestoreArray(snapshot.Feedback, _feedback);
        Array.Clear(_activeChannels);
        _activeChannelCount = 0;
        for (int channel = 0; channel < 8; channel++) RecalculateChannel(channel, recalculatePitch: false);
    }

    private static void RestoreArray<T>(T[]? source, T[] destination)
    {
        if (source is null) { Array.Clear(destination); return; }
        if (source.Length != destination.Length) throw new ArgumentException("Invalid YM2151 operator state.", nameof(source));
        source.CopyTo(destination, 0);
    }

    private long TimerAPeriod() => (1024 - ((_registers[0x10] << 2) | (_registers[0x11] & 3))) * 64L * CpuClockHz;
    private long TimerBPeriod() => (256 - _registers[0x12]) * 1024L * CpuClockHz;

    private void AdvanceTimers(long cycles)
    {
        byte control = _registers[0x14];
        if ((control & 3) == 0) return;
        long ticks = cycles * MasterClockHz;
        if ((control & 1) != 0)
        {
            _timerA += ticks;
            if (_timerA >= _timerAPeriod)
            {
                _timerA -= _timerAPeriod;
                _timerAPeriod = TimerAPeriod();
                _timerA %= _timerAPeriod;
                if ((control & 4) != 0) _status |= 1;
            }
        }
        if ((control & 2) != 0)
        {
            _timerB += ticks;
            if (_timerB >= _timerBPeriod)
            {
                _timerB -= _timerBPeriod;
                _timerBPeriod = TimerBPeriod();
                _timerB %= _timerBPeriod;
                if ((control & 8) != 0) _status |= 2;
            }
        }
    }

    private int RenderChannel(int channel)
    {
        int algorithm = _registers[0x20 + channel] & 7;
        int feedback = (_registers[0x20 + channel] >> 3) & 7;
        int a = Operator(channel, 0, feedback == 0 ? 0 : _feedback[channel] >> (8 - feedback));
        _feedback[channel] = a;
        int b = Operator(channel, 2, algorithm is 1 or 2 or 7 ? 0 : a);
        int c = Operator(channel, 1, algorithm switch { 0 => b, 1 => a + b, 2 => b, 5 => a, _ => 0 });
        int d = Operator(channel, 3, algorithm switch { 0 or 1 => c, 2 => a + c, 3 => b + c, 4 => c, 5 => a, _ => 0 });
        int output = algorithm switch { <= 3 => d, 4 => b + d, 5 => b + c + d, 6 => b + c + d, _ => a + b + c + d } >> 2;
        if (_keyMasks[channel] == 0 && _stages[channel] == 0 && _stages[channel + 8] == 0 && _stages[channel + 16] == 0 && _stages[channel + 24] == 0)
            RecalculateChannel(channel, recalculatePitch: false);
        return output;
    }

    // perf-reviewed 2026-12-18: Release 8 channels, triangle LFO, 0.1 s best of 5: 5.04 -> 5.85 ms, 0 B.
    private int Operator(int channel, int slot, int modulation)
    {
        int index = channel + slot * 8;
        int envelope = _envelopes[index];
        int stage = _stages[index];
        if (stage == 0) return 0;
        int sustainLevel = 0;
        if (stage == 2)
        {
            int sustain = _registers[0xE0 + index] >> 4;
            sustainLevel = sustain == 15 ? 992 : sustain * 32;
            if (envelope >= sustainLevel) _stages[index] = (byte)(stage = 3);
        }
        int baseRate = stage switch { 1 => (_registers[0x80 + index] & 31) * 2,
            2 => (_registers[0xA0 + index] & 31) * 2, 3 => (_registers[0xC0 + index] & 31) * 2,
            _ => (_registers[0xE0 + index] & 15) * 4 + 2 };
        if (baseRate != 0)
        {
            // Key scaling adds the key code to nonzero envelope rates, as in OPM.
            int keyCode = (_registers[0x28 + channel] & 0x7F) >> 2;
            int scale = keyCode >> (3 - (_registers[0x80 + index] >> 6));
            int rate = Math.Min(63, baseRate + scale);
            int amount = 1 << Math.Max(0, rate / 8 - 1);
            if (stage == 1)
            {
                envelope = Math.Max(0, envelope - Math.Max(1, (envelope * amount) >> 6));
                if (envelope == 0) _stages[index] = 2;
            }
            else
            {
                envelope = Math.Min(1023, envelope + amount);
                if (stage == 2 && envelope >= sustainLevel) _stages[index] = 3;
                if (envelope == 1023 && stage == 4) _stages[index] = 0;
            }
            _envelopes[index] = envelope;
        }
        int multiple = _registers[0x40 + index] & 15;
        int detune = Detune2Cents[_registers[0xC0 + index] >> 6] + DetuneCents[(_registers[0x40 + index] >> 4) & 7];
        int sensitivity = (_registers[0x38 + channel] >> 4) & 7;
        // OPM PM sensitivity shifts the signed LFO in 1/64-semitone units.
        // https://github.com/aaronsgiles/ymfm/blob/main/src/ymfm_opm.cpp
        int pm = sensitivity == 0 ? 0 : sensitivity < 6
            ? _lfoPm >> (6 - sensitivity) : _lfoPm << (sensitivity - 5);
        int pitch = detune + pm * 100 / 64;
        uint tuned = pitch == 0 ? _phaseSteps[channel]
            : (uint)Math.Min(uint.MaxValue, ((ulong)_phaseSteps[channel] * PitchRatios[pitch + PitchRatioLimit]) >> 16);
        uint step = multiple == 0 ? tuned / 2 : unchecked(tuned * (uint)multiple);
        uint phase = _operatorPhases[index]; _operatorPhases[index] = unchecked(phase + step);
        uint modPhase = unchecked(phase + (uint)(modulation << 12));
        int amSensitivity = _registers[0x38 + channel] & 3;
        int am = (_registers[0xA0 + index] & 0x80) != 0 && amSensitivity != 0
            ? _lfoAm << (amSensitivity - 1) : 0;
        int attenuation = Math.Min(1023, envelope + ((_registers[0x60 + index] & 127) * 8) + am);
        bool noise = channel == 7 && slot == 3 && (_registers[0x0F] & 0x80) != 0;
        int wave = noise
            ? (_noiseState != 0 ? short.MaxValue : -short.MaxValue)
            : Sine[(modPhase >> (32 - SineTableBits)) & (SineTableSize - 1)];
        // OPM noise uses linear attenuation, while sine operators use logarithmic gain.
        int gain = noise ? (1023 - attenuation) * 32768 / 1023 : AttenuationGains[attenuation];
        return wave * gain >> 15;
    }

    private static int[] CreateAttenuationGains()
    {
        int[] gains = new int[1024];
        for (int i = 0; i < gains.Length; i++) gains[i] = (int)Math.Round(32768 * Math.Pow(2, -i / 64.0));
        return gains;
    }

    private void ClockModulation(long samples)
    {
        long clocks = _modulationRemainder + samples * MasterClockHz;
        int divisor = 64 * SampleRate;
        long ticks = clocks / divisor;
        _modulationRemainder = (int)(clocks % divisor);
        int rate = _registers[0x18];
        uint increment = (uint)((16 | (rate & 15)) << (rate >> 4));
        _lfoCounter = (_registers[0x01] & 2) != 0 ? 0 : unchecked(_lfoCounter + increment * (uint)ticks);
        int waveform = _registers[0x1B] & 3;
        if (waveform == 3 || (_registers[0x0F] & 0x80) != 0)
        {
            int frequency = (_registers[0x0F] & 31) ^ 31;
            long steps = ticks * 2;
            long first = Math.Max(1, frequency - _noiseCounter + 1);
            if (steps < first)
            {
                _noiseLfsr = AdvanceNoise(_noiseLfsr, steps);
                _noiseCounter += (int)steps;
            }
            else
            {
                long remaining = (steps - first) % (frequency + 1);
                _noiseLfsr = AdvanceNoise(_noiseLfsr, steps - remaining);
                _noiseState = (int)(_noiseLfsr >> 17);
                _noiseLfsr = AdvanceNoise(_noiseLfsr, remaining);
                _noiseCounter = (int)remaining;
            }
        }
        int phase = (int)(_lfoCounter >> 22) & 255;
        int rawAm, rawPm;
        switch (waveform)
        {
            case 0: rawAm = 255 - phase; rawPm = (sbyte)phase; break;
            case 1: rawAm = phase < 128 ? 255 : 0; rawPm = phase < 128 ? 127 : -128; break;
            case 2:
                rawAm = phase < 128 ? (255 - phase) * 2 & 255 : phase * 2 & 255;
                // OPM derives the signed PM waveform from the triangle AM byte.
                // https://github.com/aaronsgiles/ymfm/blob/main/src/ymfm_opm.cpp
                rawPm = (sbyte)((phase & 64) != 0 ? rawAm : ~rawAm);
                break;
            default: rawAm = (int)(_noiseLfsr >> 10) & 255; rawPm = (sbyte)rawAm; break;
        }
        _lfoAm = rawAm * _amDepth >> 7;
        _lfoPm = rawPm * _pmDepth >> 7;
    }

    private static uint[] CreatePitchRatios()
    {
        uint[] ratios = new uint[PitchRatioLimit * 2 + 1];
        for (int cents = -PitchRatioLimit; cents <= PitchRatioLimit; cents++)
            ratios[cents + PitchRatioLimit] = (uint)Math.Round(65536 * Math.Pow(2, cents / 1200.0));
        return ratios;
    }

    private static uint[,] CreateNoisePowers()
    {
        uint[,] powers = new uint[63, 19];
        for (int bit = 0; bit < 19; bit++)
        {
            uint state = 1u << bit;
            powers[0, bit] = ((state << 1) & 0x3FFFF) | ((state >> 17 ^ state >> 14 ^ state >> 18) & 1) | (state & 0x40000);
        }
        for (int power = 1; power < 63; power++)
            for (int bit = 0; bit < 19; bit++)
                powers[power, bit] = ApplyNoisePower(powers, power - 1, powers[power - 1, bit]);
        return powers;
    }

    private static uint ApplyNoisePower(uint[,] powers, int power, uint state)
    {
        uint result = 0;
        for (int bit = 0; state != 0; bit++, state >>= 1)
            if ((state & 1) != 0) result ^= powers[power, bit];
        return result;
    }

    private static uint AdvanceNoise(uint state, long steps)
    {
        if (steps <= 4)
        {
            while (steps-- > 0)
                state = ((state << 1) | ((state >> 17 ^ state >> 14 ^ 1) & 1)) & 0x3FFFF;
            return state;
        }
        state |= 0x40000;
        for (int power = 0; steps != 0; power++, steps >>= 1)
            if ((steps & 1) != 0) state = ApplyNoisePower(NoisePowers, power, state);
        return state & 0x3FFFF;
    }

    private void RecalculateChannel(int channel, bool recalculatePitch)
    {
        if (recalculatePitch)
        {
            int keyCode = _registers[0x28 + channel];
            int octave = (keyCode >> 4) & 7;
            int note = keyCode & 0x0F;
            // OPM key codes contain gaps after each group of four values.
            note -= note >> 2;
            int keyFraction = (_registers[0x30 + channel] >> 2) & 0x3F;
            // Yamaha specifies KC=4A as 440 Hz at the 3.579545 MHz reference clock.
            double frequency = 17.3239144360545 * Math.Pow(2.0, octave + note / 12.0 + keyFraction / 768.0) * MasterClockHz / 3_579_545.0;
            _phaseSteps[channel] = (uint)Math.Clamp((long)Math.Round(frequency / SampleRate * uint.MaxValue), 1, uint.MaxValue);
        }

        bool wasActive = _activeChannels[channel];
        _amplitudes[channel] = CalculateAmplitude(channel);
        bool sounding = _keyMasks[channel] != 0 || _stages[channel] != 0 || _stages[channel + 8] != 0 ||
            _stages[channel + 16] != 0 || _stages[channel + 24] != 0;
        _activeChannels[channel] = sounding && _phaseSteps[channel] != 0;
        if (wasActive != _activeChannels[channel]) _activeChannelCount += _activeChannels[channel] ? 1 : -1;
    }

    private int CalculateAmplitude(int channel)
    {
        int algorithm = _registers[0x20 + channel] & 7;
        int total = 0;
        int carriers = 0;
        for (int operatorIndex = 0; operatorIndex < 4; operatorIndex++)
        {
            bool carrier = algorithm switch
            {
                <= 3 => operatorIndex == 3,
                4 => operatorIndex >= 2,
                5 or 6 => operatorIndex >= 1,
                _ => true
            };
            if (!carrier) continue;
            total += _registers[0x60 + operatorIndex * 8 + channel] & 0x7F;
            carriers++;
        }
        int attenuation = carriers == 0 ? 127 : total / carriers;
        return (127 - attenuation) * 128;
    }

    private void PushSample(short left, short right)
    {
        if (_sampleCount == SampleBufferCapacity)
        {
            _sampleHead = (_sampleHead + 1) & SampleBufferMask;
            _sampleCount--;
        }
        int index = (_sampleHead + _sampleCount) & SampleBufferMask;
        _samples[index] = left;
        _rightSamples[index] = right;
        _sampleCount++;
    }

    private void PushSilence(long count)
    {
        if (count >= SampleBufferCapacity)
        {
            Array.Clear(_samples);
            Array.Clear(_rightSamples);
            _sampleHead = 0;
            _sampleCount = SampleBufferCapacity;
            return;
        }

        int samples = (int)count;
        int overflow = Math.Max(0, _sampleCount + samples - SampleBufferCapacity);
        _sampleHead = (_sampleHead + overflow) & SampleBufferMask;
        _sampleCount -= overflow;
        int tail = (_sampleHead + _sampleCount) & SampleBufferMask;
        int first = Math.Min(samples, SampleBufferCapacity - tail);
        Array.Clear(_samples, tail, first);
        Array.Clear(_rightSamples, tail, first);
        if (first < samples)
        {
            Array.Clear(_samples, 0, samples - first);
            Array.Clear(_rightSamples, 0, samples - first);
        }
        _sampleCount += samples;
    }

    private static short[] CreateSineTable()
    {
        short[] table = new short[SineTableSize];
        for (int i = 0; i < table.Length; i++) table[i] = (short)Math.Round(Math.Sin(i * (Math.PI * 2.0 / table.Length)) * short.MaxValue);
        return table;
    }
}
