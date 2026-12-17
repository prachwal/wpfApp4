using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.TexasInstruments;

public sealed record Sn76489Snapshot(byte[] Registers, int[] TonePeriods, int LatchedRegister, int[] Counters, bool[] Levels, ushort NoiseLfsr,
    int NoiseCounter, bool NoiseLevel, long ClockRemainder, long SamplePhase, short Output, short[] Ring, int RingRead, int RingCount);

/// <summary>SN76489-style 3 tone + white/periodic noise PSG clocked at master/15.</summary>
public sealed class Sn76489Psg : IAudioStreamAvailability
{
    public const int SampleRate = 44_100;
    private static readonly short[] Attenuation = [8192, 6507, 5168, 4105, 3261, 2590, 2057, 1634, 1298, 1031, 819, 650, 516, 410, 326, 0];
    private readonly byte[] _registers = new byte[8];
    private readonly int[] _tonePeriods = [1, 1, 1];
    private readonly int[] _counters = new int[4];
    private readonly bool[] _levels = [true, true, true, true];
    private readonly short[] _ring = new short[16384];
    private int _ringRead, _ringCount;
    private int _latchedRegister;
    private ushort _noiseLfsr = 0x8000;
    private int _noiseCounter = 1;
    private bool _noiseLevel = true;
    private long _clockRemainder, _samplePhase;
    private short _output;

    int IAudioStreamSource.SampleRate => SampleRate;
    public bool HasAudioStream => true;
    public Sn76489Snapshot Capture() => new((byte[])_registers.Clone(), (int[])_tonePeriods.Clone(), _latchedRegister, (int[])_counters.Clone(), (bool[])_levels.Clone(), _noiseLfsr, _noiseCounter, _noiseLevel, _clockRemainder, _samplePhase, _output, (short[])_ring.Clone(), _ringRead, _ringCount);
    public void Restore(Sn76489Snapshot s)
    { if (s.Ring.Length != _ring.Length) throw new ArgumentException("Invalid PSG snapshot.", nameof(s)); s.Registers.CopyTo(_registers, 0); s.TonePeriods.CopyTo(_tonePeriods, 0); s.Counters.CopyTo(_counters, 0); s.Levels.CopyTo(_levels, 0); _latchedRegister=s.LatchedRegister; _noiseLfsr=s.NoiseLfsr; _noiseCounter=s.NoiseCounter; _noiseLevel=s.NoiseLevel; _clockRemainder=s.ClockRemainder; _samplePhase=s.SamplePhase; _output=s.Output; s.Ring.CopyTo(_ring,0); _ringRead=s.RingRead; _ringCount=s.RingCount; }

    public void Reset()
    {
        Array.Clear(_registers); Array.Clear(_counters); Array.Fill(_levels, true); Array.Fill(_tonePeriods, 1);
        for (int channel = 0; channel < 4; channel++) _registers[channel * 2 + 1] = 15;
        _latchedRegister = 0; _noiseLfsr = 0x8000; _noiseCounter = 1; _noiseLevel = true;
        _clockRemainder = _samplePhase = 0; _output = 0; _ringRead = _ringCount = 0;
    }

    public void Write(byte value)
    {
        int index;
        if ((value & 0x80) != 0)
        {
            int channel = (value >> 5) & 3;
            bool volume = (value & 0x10) != 0;
            index = channel * 2 + (volume ? 1 : 0);
            _latchedRegister = index;
            if (volume) _registers[index] = (byte)(value & 15);
            else if (channel == 3) { _registers[index] = (byte)(value & 7); _noiseLfsr = 0x8000; _noiseCounter = 0; }
            else _tonePeriods[channel] = (_tonePeriods[channel] & 0x3F0) | (value & 15);
        }
        else
        {
            index = _latchedRegister;
            if ((index & 1) == 1) _registers[index] = (byte)(value & 15);
            else if (index == 6) { _registers[index] = (byte)(value & 7); _noiseLfsr = 0x8000; }
            else _tonePeriods[index / 2] = (_tonePeriods[index / 2] & 15) | ((value & 0x3F) << 4);
        }
    }

    public void Advance(long masterTicks, int masterClockHz)
    {
        long scaled = masterTicks + _clockRemainder;
        int clocks = (int)(scaled / 15);
        _clockRemainder = scaled % 15;
        int sampleClockHz = masterClockHz / 15;
        int remaining = clocks;
        while (remaining > 0)
        {
            int clocksToSample = (int)((sampleClockHz - _samplePhase + SampleRate - 1) / SampleRate);
            if (remaining < clocksToSample)
            {
                AdvanceOscillators(remaining);
                _samplePhase += remaining * (long)SampleRate;
                break;
            }
            AdvanceOscillators(clocksToSample);
            remaining -= clocksToSample;
            _samplePhase += clocksToSample * (long)SampleRate - sampleClockHz;
            RenderSample();
        }
    }

    private void AdvanceOscillators(int clocks)
    {
        if (clocks == 0) return;
        for (int i = 0; i < 3; i++)
        {
            int period = Math.Max(1, _tonePeriods[i] & 0x3FF);
            int total = _counters[i] + clocks;
            int toggles = total / (period * 16);
            _counters[i] = total % (period * 16);
            if ((toggles & 1) != 0) _levels[i] = !_levels[i];
        }
        int noisePeriod = NoisePeriod;
        int noiseTotal = _noiseCounter + clocks;
        while (noiseTotal >= noisePeriod)
        {
            noiseTotal -= noisePeriod;
            // 16-bitowy rejestr przesuwny SN76489 (Sega): szum biały sprzęga bity 0 i 3, okresowy przepisuje bit 0 (okres 16 kroków).
            int feedback = (_registers[6] & 4) != 0 ? (_noiseLfsr & 1) ^ ((_noiseLfsr >> 3) & 1) : _noiseLfsr & 1;
            _noiseLfsr = (ushort)((_noiseLfsr >> 1) | (feedback << 15));
            _noiseLevel = (_noiseLfsr & 1) != 0;
        }
        _noiseCounter = noiseTotal;
    }

    private void RenderSample()
    {
        int mix = 0;
        for (int i = 0; i < 3; i++) if (_levels[i]) mix += Attenuation[_registers[i * 2 + 1] & 15];
        if (_noiseLevel) mix += Attenuation[_registers[7] & 15];
        _output = (short)(mix / 2);
        int write = (_ringRead + _ringCount) & 16383;
        _ring[write] = _output;
        if (_ringCount == _ring.Length) { _ringRead = (_ringRead + 1) & 16383; }
        else _ringCount++;
    }

    public int ReadSamples(Span<short> destination)
    {
        int count = Math.Min(destination.Length, _ringCount);
        for (int i = 0; i < count; i++) destination[i] = _ring[(_ringRead + i) & 16383];
        if (count < destination.Length) destination[count..].Fill(_output);
        _ringRead = (_ringRead + count) & 16383; _ringCount -= count;
        return count;
    }

    /// <summary>Takty wejściowe (master/15) między krokami rejestru szumu: 512, 1024, 2048 albo, przy wartości 3, jeden pełny okres generatora tonu 2 (32 × N).</summary>
    private int NoisePeriod => (_registers[6] & 3) switch { 0 => 0x200, 1 => 0x400, 2 => 0x800, _ => Math.Max(1, _tonePeriods[2] & 0x3FF) * 32 };
}
