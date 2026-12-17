namespace WpfApp4.Emu.Machines.X68000;

/// <summary>Snapshot of the deterministic YM2151 subset and its pending mono output samples.</summary>
public sealed record X68000OpmSnapshot(byte[] Registers, uint[] Phases, uint[] PhaseSteps, bool[] Keyed,
    short[] Samples, int SampleHead, int SampleCount, long SampleRemainder, byte Address = 0,
    uint[]? OperatorPhases = null, int[]? Envelopes = null, byte[]? EnvelopeStages = null,
    byte[]? KeyMasks = null, int[]? Feedback = null, long TimerA = 0, long TimerB = 0, byte Status = 0);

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
    private byte _status;
    private readonly short[] _samples = new short[SampleBufferCapacity];
    private byte _address;
    private int _sampleHead;
    private int _sampleCount;
    private int _activeChannelCount;
    private long _sampleRemainder;

    public void WriteAddress(byte value) => _address = value;

    public void WriteData(byte value)
    {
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
                int index = channel + op * 8;
                if ((mask & (1 << op)) != 0 && (prior & (1 << op)) == 0)
                { _operatorPhases[index] = 0; _envelopes[index] = 1023; _stages[index] = 1; }
                else if ((mask & (1 << op)) == 0 && (prior & (1 << op)) != 0) _stages[index] = 4;
            }
            bool keyed = mask != 0;
            _keyed[channel] = keyed;
            if (keyed) _phases[channel] = 0;
            RecalculateChannel(channel, recalculatePitch: false);
        }
        else if (address == 0x14)
        {
            if ((value & 0x10) != 0) _status &= 0xFE;
            if ((value & 0x20) != 0) _status &= 0xFD;
            if ((value & 1) != 0 && (previous & 1) == 0) _timerA = 0;
            if ((value & 2) != 0 && (previous & 2) == 0) _timerB = 0;
        }
        else if (address is >= 0x20 and <= 0x27 || address is >= 0x28 and <= 0x2F || address is >= 0x30 and <= 0x37 || address is >= 0x60 and <= 0x7F)
        {
            int channel = address & 7;
            RecalculateChannel(channel, recalculatePitch: address is >= 0x28 and <= 0x37);
        }
    }

    public byte ReadStatus() => _status;
    public bool AdpcmHalfClock => (_registers[0x1B] & 0x80) != 0;
    public bool Irq => ((_status & 1) != 0 && (_registers[0x14] & 4) != 0) ||
        ((_status & 2) != 0 && (_registers[0x14] & 8) != 0);

    public void Advance(long cpuCycles)
    {
        if (cpuCycles <= 0) return;
        AdvanceTimers(cpuCycles);
        _sampleRemainder += cpuCycles * SampleRate;
        long samplesDue = _sampleRemainder / CpuClockHz;
        _sampleRemainder %= CpuClockHz;
        if (samplesDue == 0) return;
        if (_activeChannelCount == 0)
        {
            PushSilence(samplesDue);
            return;
        }

        if (samplesDue > SampleBufferCapacity)
        {
            long skipped = samplesDue - SampleBufferCapacity;
            for (int channel = 0; channel < 8; channel++)
                if (_activeChannels[channel]) _phases[channel] = unchecked(_phases[channel] + _phaseSteps[channel] * (uint)skipped);
            samplesDue = SampleBufferCapacity;
            _sampleHead = 0;
            _sampleCount = 0;
        }

        for (long sampleIndex = 0; sampleIndex < samplesDue; sampleIndex++)
        {
            int mix = 0;
            for (int channel = 0; channel < 8; channel++)
            {
                if (!_activeChannels[channel]) continue;
                mix += RenderChannel(channel);
            }
            PushSample((short)Math.Clamp(mix, short.MinValue, short.MaxValue));
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        int count = Math.Min(destination.Length, _sampleCount);
        int first = Math.Min(count, SampleBufferCapacity - _sampleHead);
        _samples.AsSpan(_sampleHead, first).CopyTo(destination);
        int remaining = count - first;
        if (remaining > 0) _samples.AsSpan(0, remaining).CopyTo(destination[first..]);
        _sampleHead = (_sampleHead + count) & SampleBufferMask;
        _sampleCount -= count;
        return count;
    }

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Clear(_phases);
        Array.Clear(_phaseSteps);
        Array.Clear(_keyed);
        Array.Clear(_activeChannels);
        Array.Clear(_amplitudes);
        Array.Clear(_operatorPhases); Array.Clear(_envelopes); Array.Clear(_stages); Array.Clear(_keyMasks); Array.Clear(_feedback);
        _timerA = _timerB = 0; _status = 0;
        _address = 0;
        _sampleHead = 0;
        _sampleCount = 0;
        _activeChannelCount = 0;
        _sampleRemainder = 0;
    }

    public X68000OpmSnapshot Capture() => new((byte[])_registers.Clone(), (uint[])_phases.Clone(),
        (uint[])_phaseSteps.Clone(), (bool[])_keyed.Clone(), (short[])_samples.Clone(), _sampleHead, _sampleCount, _sampleRemainder,
        _address, (uint[])_operatorPhases.Clone(), (int[])_envelopes.Clone(), (byte[])_stages.Clone(), (byte[])_keyMasks.Clone(),
        (int[])_feedback.Clone(), _timerA, _timerB, _status);

    public void Restore(X68000OpmSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Registers.Length != _registers.Length || snapshot.Phases.Length != _phases.Length ||
            snapshot.PhaseSteps.Length != _phaseSteps.Length || snapshot.Keyed.Length != _keyed.Length ||
            snapshot.Samples.Length != SampleBufferCapacity || (uint)snapshot.SampleHead >= SampleBufferCapacity ||
            (uint)snapshot.SampleCount > SampleBufferCapacity || snapshot.SampleRemainder < 0 || snapshot.SampleRemainder >= CpuClockHz)
            throw new ArgumentException("Invalid YM2151 snapshot.", nameof(snapshot));
        snapshot.Registers.CopyTo(_registers, 0);
        snapshot.Phases.CopyTo(_phases, 0);
        snapshot.PhaseSteps.CopyTo(_phaseSteps, 0);
        snapshot.Keyed.CopyTo(_keyed, 0);
        snapshot.Samples.CopyTo(_samples, 0);
        _sampleHead = snapshot.SampleHead;
        _sampleCount = snapshot.SampleCount;
        _sampleRemainder = snapshot.SampleRemainder;
        _address = snapshot.Address; _timerA = snapshot.TimerA; _timerB = snapshot.TimerB; _status = snapshot.Status;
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

    private void AdvanceTimers(long cycles)
    {
        byte control = _registers[0x14];
        if ((control & 3) == 0) return;
        long ticks = cycles * MasterClockHz;
        if ((control & 1) != 0)
        {
            long period = (1024 - ((_registers[0x10] << 2) | (_registers[0x11] & 3))) * 64L * CpuClockHz;
            _timerA += ticks;
            if (_timerA >= period) { _timerA %= period; if ((control & 4) != 0) _status |= 1; }
        }
        if ((control & 2) != 0)
        {
            long period = (256 - _registers[0x12]) * 1024L * CpuClockHz;
            _timerB += ticks;
            if (_timerB >= period) { _timerB %= period; if ((control & 8) != 0) _status |= 2; }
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

    private int Operator(int channel, int slot, int modulation)
    {
        int index = channel + slot * 8;
        int envelope = _envelopes[index];
        int stage = _stages[index];
        if (stage == 0) return 0;
        int rate = stage switch { 1 => _registers[0x80 + index] & 31, 2 => _registers[0xA0 + index] & 31,
            3 => _registers[0xC0 + index] & 31, _ => ((_registers[0xE0 + index] & 15) * 2 + 1) };
        if (rate != 0)
        {
            int amount = 1 << Math.Clamp(rate / 4 - 1, 0, 7);
            if (stage == 1)
            {
                envelope = Math.Max(0, envelope - Math.Max(1, (envelope * amount) >> 6));
                if (envelope == 0) _stages[index] = 2;
            }
            else
            {
                envelope = Math.Min(1023, envelope + amount);
                if (stage == 2 && envelope >= ((_registers[0xE0 + index] >> 4) * 64)) _stages[index] = 3;
                if (envelope == 1023 && stage == 4) _stages[index] = 0;
            }
            _envelopes[index] = envelope;
        }
        int multiple = _registers[0x40 + index] & 15;
        uint step = multiple == 0 ? _phaseSteps[channel] / 2 : unchecked(_phaseSteps[channel] * (uint)multiple);
        uint phase = _operatorPhases[index]; _operatorPhases[index] = unchecked(phase + step);
        uint modPhase = unchecked(phase + (uint)(modulation << 12));
        int amplitude = Math.Max(0, 1023 - envelope - ((_registers[0x60 + index] & 127) * 8));
        return Sine[(modPhase >> (32 - SineTableBits)) & (SineTableSize - 1)] * amplitude >> 10;
    }

    private void RecalculateChannel(int channel, bool recalculatePitch)
    {
        if (recalculatePitch)
        {
            int keyCode = _registers[0x28 + channel];
            int octave = (keyCode >> 4) & 7;
            int note = keyCode & 0x0F;
            if (note > 11) note = 11;
            int keyFraction = (_registers[0x30 + channel] >> 2) & 0x3F;
            double frequency = 16.351597831287414 * Math.Pow(2.0, octave + note / 12.0 + keyFraction / 768.0) * MasterClockHz / 4_000_000.0;
            _phaseSteps[channel] = (uint)Math.Clamp((long)Math.Round(frequency / SampleRate * uint.MaxValue), 1, uint.MaxValue);
        }

        bool wasActive = _activeChannels[channel];
        byte routing = _registers[0x20 + channel];
        _amplitudes[channel] = CalculateAmplitude(channel);
        bool sounding = _keyMasks[channel] != 0 || _stages[channel] != 0 || _stages[channel + 8] != 0 ||
            _stages[channel + 16] != 0 || _stages[channel + 24] != 0;
        _activeChannels[channel] = sounding && _phaseSteps[channel] != 0 && (routing & 0xC0) != 0;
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

    private void PushSample(short sample)
    {
        if (_sampleCount == SampleBufferCapacity)
        {
            _sampleHead = (_sampleHead + 1) & SampleBufferMask;
            _sampleCount--;
        }
        _samples[(_sampleHead + _sampleCount) & SampleBufferMask] = sample;
        _sampleCount++;
    }

    private void PushSilence(long count)
    {
        if (count >= SampleBufferCapacity)
        {
            Array.Clear(_samples);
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
        if (first < samples) Array.Clear(_samples, 0, samples - first);
        _sampleCount += samples;
    }

    private static short[] CreateSineTable()
    {
        short[] table = new short[SineTableSize];
        for (int i = 0; i < table.Length; i++) table[i] = (short)Math.Round(Math.Sin(i * (Math.PI * 2.0 / table.Length)) * short.MaxValue);
        return table;
    }
}
