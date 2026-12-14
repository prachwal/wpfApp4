namespace WpfApp4.Emu.Machines.X68000;

/// <summary>Snapshot of the deterministic YM2151 subset and its pending mono output samples.</summary>
public sealed record X68000OpmSnapshot(byte[] Registers, uint[] Phases, uint[] PhaseSteps, bool[] Keyed,
    short[] Samples, int SampleHead, int SampleCount, long SampleRemainder);

/// <summary>
/// Allocation-free, approximate YM2151 output for X68000. It models register addressing, channel keying,
/// pitch, carrier total levels and stereo enable; operator modulation, envelopes, noise and timers are omitted.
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
        _registers[address] = value;
        if (address == 0x08)
        {
            int channel = value & 7;
            bool keyed = (value & 0x78) != 0;
            _keyed[channel] = keyed;
            if (keyed) _phases[channel] = 0;
            RecalculateChannel(channel, recalculatePitch: false);
        }
        else if (address is >= 0x20 and <= 0x27 || address is >= 0x28 and <= 0x2F || address is >= 0x30 and <= 0x37 || address is >= 0x60 and <= 0x7F)
        {
            int channel = address & 7;
            RecalculateChannel(channel, recalculatePitch: address is >= 0x28 and <= 0x37);
        }
    }

    public static byte ReadStatus() => 0; // Timer/busy status is not implemented.

    public void Advance(long cpuCycles)
    {
        if (cpuCycles <= 0) return;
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
                uint phase = _phases[channel];
                mix += Sine[(phase >> (32 - SineTableBits)) & (SineTableSize - 1)] * _amplitudes[channel] >> 15;
                _phases[channel] = unchecked(phase + _phaseSteps[channel]);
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
        _address = 0;
        _sampleHead = 0;
        _sampleCount = 0;
        _activeChannelCount = 0;
        _sampleRemainder = 0;
    }

    public X68000OpmSnapshot Capture() => new((byte[])_registers.Clone(), (uint[])_phases.Clone(),
        (uint[])_phaseSteps.Clone(), (bool[])_keyed.Clone(), (short[])_samples.Clone(), _sampleHead, _sampleCount, _sampleRemainder);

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
        Array.Clear(_activeChannels);
        _activeChannelCount = 0;
        for (int channel = 0; channel < 8; channel++) RecalculateChannel(channel, recalculatePitch: false);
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
        _activeChannels[channel] = _keyed[channel] && _phaseSteps[channel] != 0 && (routing & 0xC0) != 0 && _amplitudes[channel] != 0;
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
