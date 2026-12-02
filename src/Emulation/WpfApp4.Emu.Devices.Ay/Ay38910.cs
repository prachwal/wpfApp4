using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Ay;

public enum AyVariant { Ay38910, Ym2149 }

public sealed record Ay38910StateSnapshot(
    byte[] Registers,
    byte SelectedRegister,
    long ToneCounter0,
    long ToneCounter1,
    long ToneCounter2,
    bool ToneLevel0,
    bool ToneLevel1,
    bool ToneLevel2,
    int NoisePeriodCounter,
    uint NoiseLfsr,
    bool NoiseLevel,
    long EnvelopeCycleCounter,
    long EnvelopeProgress,
    int DividerCounter,
    long SampleAccumulator,
    int Output);

// perf-reviewed 2026-12-02: AY-3-8910 +114% (commit 80f5d4f).
/// <summary>Generator dźwięku PSG AY-3-8910/YM2149 z trzema kanałami, szumem i obwiednią.</summary>
public sealed class Ay38910 : IPortMapped, IMemoryMapped, IPcmOutput
{
    public const int DefaultClockHz = 1_773_400;
    public const int SampleRateHz = 44_100;
    private readonly long _clockHz;
    private readonly AyVariant _variant;
    private readonly int _clockDivider;
    private readonly byte[] _registers = new byte[16];
    // Okresy ≥ 1 liczone przy zapisie rejestru, a nie w każdym takcie zegara.
    private readonly int[] _tonePeriods = [1, 1, 1];
    private int _noisePeriod = 1;
    private int _envelopePeriod = 1;
    private long _toneLimit0 = 8;
    private long _toneLimit1 = 8;
    private long _toneLimit2 = 8;
    private int _noiseLimit = 16;
    private long _envelopeLimit;
    // Wyjście kanału dla poziomu głośności 0..max (Math.Pow tylko raz, przy tworzeniu układu).
    private readonly int[] _levelOutput;
    private long _toneCounter0;
    private long _toneCounter1;
    private long _toneCounter2;
    private bool _toneLevel0;
    private bool _toneLevel1;
    private bool _toneLevel2;
    private int _noisePeriodCounter;
    private uint _noiseLfsr = 1;
    private bool _noiseLevel = true;
    private long _envelopeCycleCounter;
    private long _envelopeProgress;
    private byte _selectedRegister;
    private int _dividerCounter;
    private long _sampleAccumulator;
    private int _output;

    public Ay38910(long clockHz = DefaultClockHz, AyVariant variant = AyVariant.Ay38910, int clockDivider = 1)
    {
        _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
        if (!Enum.IsDefined(variant)) throw new ArgumentOutOfRangeException(nameof(variant));
        _variant = variant;
        _clockDivider = clockDivider > 0 ? clockDivider : throw new ArgumentOutOfRangeException(nameof(clockDivider));
        _levelOutput = BuildLevelTable(variant);
        Reset();
    }

    public string Name => _variant == AyVariant.Ay38910 ? "AY-3-8910" : "YM2149";
    public long ClockHz => _clockHz;
    public byte SelectedRegister => _selectedRegister;
    public byte PortAInput { get; set; } = 0xFF;
    public byte PortBInput { get; set; } = 0xFF;
    public event Action<byte>? PortAOutput;
    public event Action<byte>? PortBOutput;
    public short Output => (short)_output;
    public int EnvelopeStep => EnvelopeLevel;
    public PcmRing? Pcm { get; private set; }
    private int EnvelopeMaximum => _variant == AyVariant.Ym2149 ? 31 : 15;
    private int EnvelopeLevel => GetEnvelopeLevel(_envelopeProgress);

    public void AttachOutput(PcmRing ring) => Pcm = ring ?? throw new ArgumentNullException(nameof(ring));
    public byte In(ushort port) => Read(_selectedRegister);
    public void Out(ushort port, byte value)
    {
        if ((port & 1) == 0) _selectedRegister = (byte)(value & 0x0F);
        else Write(_selectedRegister, value);
    }
    public byte Read(uint offset) => Read(_selectedRegister);
    public void Write(uint offset, byte value)
    {
        if ((offset & 1) == 0) _selectedRegister = (byte)(value & 0x0F);
        else Write(_selectedRegister, value);
    }

    public byte ReadRegister(int register)
    {
        var index = register & 0x0F;
        if (index == 14 && (_registers[7] & 0x40) == 0) return PortAInput;
        if (index == 15 && (_registers[7] & 0x80) == 0) return PortBInput;
        return _registers[index];
    }

    public void WriteRegister(int register, byte value) => Write(register & 0x0F, value);

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        if (cycles == 1)
        {
            if (++_dividerCounter >= _clockDivider)
            {
                _dividerCounter = 0;
                TickGeneratorsFast();
            }

            _sampleAccumulator += SampleRateHz;
            if (_sampleAccumulator >= _clockHz)
            {
                _sampleAccumulator -= _clockHz;
                _output = MixOutput();
                Pcm?.Write((short)_output);
            }

            return;
        }

        var pcm = Pcm;
        Span<short> pcmBatch = pcm is not null ? stackalloc short[256] : Span<short>.Empty;
        int batchCount = 0;

        while (cycles > 0)
        {
            long remainingToSample = _clockHz - _sampleAccumulator;
            long cyclesToSample = (remainingToSample + SampleRateHz - 1) / SampleRateHz;
            if (cycles < cyclesToSample)
            {
                AdvanceDividedGenerators(cycles);
                _sampleAccumulator += cycles * SampleRateHz;
                break;
            }

            AdvanceDividedGenerators(cyclesToSample);
            _sampleAccumulator += cyclesToSample * SampleRateHz - _clockHz;
            cycles -= cyclesToSample;
            _output = MixOutput();

            if (pcm is not null)
            {
                pcmBatch[batchCount++] = (short)_output;
                if (batchCount == pcmBatch.Length)
                {
                    pcm.Write(pcmBatch);
                    batchCount = 0;
                }
            }
        }

        if (batchCount > 0 && pcm is not null)
        {
            pcm.Write(pcmBatch[..batchCount]);
        }
    }

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Fill(_tonePeriods, 1);
        _noisePeriod = _envelopePeriod = 1;
        _toneLimit0 = _toneLimit1 = _toneLimit2 = 8;
        _noiseLimit = 16;
        _envelopeLimit = _variant == AyVariant.Ym2149 ? 8L : 16L;
        _toneCounter0 = _toneCounter1 = _toneCounter2 = 0;
        _toneLevel0 = _toneLevel1 = _toneLevel2 = false;
        _noisePeriodCounter = 0;
        _noiseLfsr = 1;
        _noiseLevel = true;
        _envelopeCycleCounter = 0;
        _envelopeProgress = 0;
        _selectedRegister = 0;
        _dividerCounter = 0;
        _sampleAccumulator = 0;
        _output = 0;
        Pcm?.Clear();
    }

    public Ay38910StateSnapshot CaptureState() => new(
        (byte[])_registers.Clone(),
        _selectedRegister,
        _toneCounter0,
        _toneCounter1,
        _toneCounter2,
        _toneLevel0,
        _toneLevel1,
        _toneLevel2,
        _noisePeriodCounter,
        _noiseLfsr,
        _noiseLevel,
        _envelopeCycleCounter,
        _envelopeProgress,
        _dividerCounter,
        _sampleAccumulator,
        _output);

    public void RestoreState(Ay38910StateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Registers is null || snapshot.Registers.Length != 16)
        {
            throw new ArgumentException("AY snapshot must contain 16 registers.", nameof(snapshot));
        }

        for (int i = 0; i < 16; i++)
        {
            Write(i, snapshot.Registers[i]);
        }

        _selectedRegister = (byte)(snapshot.SelectedRegister & 0x0F);
        _toneCounter0 = snapshot.ToneCounter0;
        _toneCounter1 = snapshot.ToneCounter1;
        _toneCounter2 = snapshot.ToneCounter2;
        _toneLevel0 = snapshot.ToneLevel0;
        _toneLevel1 = snapshot.ToneLevel1;
        _toneLevel2 = snapshot.ToneLevel2;
        _noisePeriodCounter = snapshot.NoisePeriodCounter;
        _noiseLfsr = snapshot.NoiseLfsr == 0 ? 1u : snapshot.NoiseLfsr;
        _noiseLevel = snapshot.NoiseLevel;
        _envelopeCycleCounter = snapshot.EnvelopeCycleCounter;
        _envelopeProgress = snapshot.EnvelopeProgress;
        _dividerCounter = snapshot.DividerCounter;
        _sampleAccumulator = snapshot.SampleAccumulator;
        _output = snapshot.Output;
        Pcm?.Clear();
    }

    public int ChannelOutput(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, 3);
        var mixer = _registers[7];
        var toneLevel = channel switch
        {
            0 => _toneLevel0,
            1 => _toneLevel1,
            _ => _toneLevel2,
        };
        var passesTone = (mixer & (1 << channel)) != 0 || toneLevel;
        var passesNoise = (mixer & (1 << (channel + 3))) != 0 || _noiseLevel;
        if (!passesTone || !passesNoise) return 0;
        var volume = _registers[8 + channel];
        // YM2149 ma 5-bitową skalę: 4-bitowy poziom stały idzie na nieparzyste kroki (2v+1), obwiednia używa pełnych 32.
        var fixedLevel = volume & 0x0F;
        if (_variant == AyVariant.Ym2149 && fixedLevel != 0) fixedLevel = fixedLevel * 2 + 1;
        var level = (volume & 0x10) != 0 ? EnvelopeLevel : fixedLevel;
        // Wyjście kanału jest jednobiegunowe (0..amplituda), jak w układzie; składową stałą usuwa dopiero tor audio.
        return _levelOutput[level];
    }

    private static int[] BuildLevelTable(AyVariant variant)
    {
        var maximum = variant == AyVariant.Ym2149 ? 31 : 15;
        var stepsPerOctave = variant == AyVariant.Ym2149 ? 4d : 2d; // AY: 3 dB na krok, YM: 1,5 dB
        var table = new int[maximum + 1];
        for (var level = 1; level <= maximum; level++)
            table[level] = (int)Math.Round(Math.Pow(2, (level - maximum) / stepsPerOctave) * short.MaxValue);
        return table;
    }

    private byte Read(int register) => ReadRegister(register);

    private void Write(int register, byte value)
    {
        var index = register & 0x0F;
        value = index switch
        {
            1 or 3 or 5 => (byte)(value & 0x0F),
            6 => (byte)(value & 0x1F),
            >= 8 and <= 10 => (byte)(value & 0x1F),
            13 => (byte)(value & 0x0F),
            _ => value,
        };
        _registers[index] = value;
        if (index <= 5)
        {
            var channel = index >> 1;
            var period = Math.Max(1, _registers[channel * 2] | ((_registers[channel * 2 + 1] & 0x0F) << 8));
            _tonePeriods[channel] = period;
            long limit = 8L * period;
            switch (channel)
            {
                case 0: _toneLimit0 = limit; break;
                case 1: _toneLimit1 = limit; break;
                default: _toneLimit2 = limit; break;
            }
        }
        else if (index == 6)
        {
            _noisePeriod = Math.Max(1, value & 0x1F);
            _noiseLimit = 16 * _noisePeriod;
        }
        else if (index is 11 or 12)
        {
            _envelopePeriod = Math.Max(1, _registers[11] | (_registers[12] << 8));
            _envelopeLimit = (_variant == AyVariant.Ym2149 ? 8L : 16L) * _envelopePeriod;
        }
        if (index == 13) { _envelopeProgress = 0; _envelopeCycleCounter = 0; }
        if (index == 7)
        {
            if ((_registers[7] & 0x40) != 0) PortAOutput?.Invoke(_registers[14]);
            if ((_registers[7] & 0x80) != 0) PortBOutput?.Invoke(_registers[15]);
        }
        if (index == 14 && (_registers[7] & 0x40) != 0) PortAOutput?.Invoke(value);
        if (index == 15 && (_registers[7] & 0x80) != 0) PortBOutput?.Invoke(value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void TickGeneratorsFast()
    {
        if (++_toneCounter0 >= _toneLimit0) { _toneCounter0 = 0; _toneLevel0 = !_toneLevel0; }
        if (++_toneCounter1 >= _toneLimit1) { _toneCounter1 = 0; _toneLevel1 = !_toneLevel1; }
        if (++_toneCounter2 >= _toneLimit2) { _toneCounter2 = 0; _toneLevel2 = !_toneLevel2; }
        if (++_noisePeriodCounter >= _noiseLimit)
        {
            _noisePeriodCounter = 0;
            var feedback = (_noiseLfsr ^ (_noiseLfsr >> 3)) & 1;
            _noiseLfsr = (_noiseLfsr >> 1) | (feedback << 16);
            _noiseLevel = (_noiseLfsr & 1) != 0;
        }

        if (++_envelopeCycleCounter >= _envelopeLimit) { _envelopeCycleCounter = 0; _envelopeProgress++; }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AdvanceDividedGenerators(long cycles)
    {
        if (_clockDivider == 1)
        {
            AdvanceGenerators(cycles);
            return;
        }

        long total = _dividerCounter + cycles;
        if (total < _clockDivider)
        {
            _dividerCounter = (int)total;
            return;
        }

        long ticks = total / _clockDivider;
        _dividerCounter = (int)(total % _clockDivider);
        AdvanceGenerators(ticks);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AdvanceGenerators(long ticks)
    {
        AdvanceToneChannel(ref _toneCounter0, ref _toneLevel0, _toneLimit0, ticks);
        AdvanceToneChannel(ref _toneCounter1, ref _toneLevel1, _toneLimit1, ticks);
        AdvanceToneChannel(ref _toneCounter2, ref _toneLevel2, _toneLimit2, ticks);

        long noiseTotal = _noisePeriodCounter + ticks;
        if (noiseTotal >= _noiseLimit)
        {
            long steps;
            if (_noisePeriodCounter >= _noiseLimit)
            {
                long rem = ticks - 1;
                steps = 1 + rem / _noiseLimit;
                _noisePeriodCounter = (int)(rem % _noiseLimit);
            }
            else
            {
                steps = noiseTotal / _noiseLimit;
                _noisePeriodCounter = (int)(noiseTotal % _noiseLimit);
            }

            uint lfsr = _noiseLfsr;
            for (long s = 0; s < steps; s++)
            {
                uint feedback = (lfsr ^ (lfsr >> 3)) & 1;
                lfsr = (lfsr >> 1) | (feedback << 16);
            }

            _noiseLfsr = lfsr;
            _noiseLevel = (lfsr & 1) != 0;
        }
        else
        {
            _noisePeriodCounter = (int)noiseTotal;
        }

        long envTotal = _envelopeCycleCounter + ticks;
        if (envTotal >= _envelopeLimit)
        {
            if (_envelopeCycleCounter >= _envelopeLimit)
            {
                long rem = ticks - 1;
                _envelopeProgress += 1 + rem / _envelopeLimit;
                _envelopeCycleCounter = rem % _envelopeLimit;
            }
            else
            {
                _envelopeProgress += envTotal / _envelopeLimit;
                _envelopeCycleCounter = envTotal % _envelopeLimit;
            }
        }
        else
        {
            _envelopeCycleCounter = envTotal;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AdvanceToneChannel(ref long counter, ref bool level, long limit, long ticks)
    {
        long total = counter + ticks;
        if (total < limit)
        {
            counter = total;
            return;
        }

        long flips;
        if (counter >= limit)
        {
            long rem = ticks - 1;
            flips = 1 + rem / limit;
            counter = rem % limit;
        }
        else
        {
            flips = total / limit;
            counter = total % limit;
        }

        if ((flips & 1) != 0)
        {
            level = !level;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int MixOutput()
    {
        int mixer = _registers[7];
        int envLevel = -1;
        int sum = 0;

        if (((mixer & 1) != 0 || _toneLevel0) && ((mixer & 8) != 0 || _noiseLevel))
        {
            sum += GetVolumeOutput(_registers[8], ref envLevel);
        }

        if (((mixer & 2) != 0 || _toneLevel1) && ((mixer & 16) != 0 || _noiseLevel))
        {
            sum += GetVolumeOutput(_registers[9], ref envLevel);
        }

        if (((mixer & 4) != 0 || _toneLevel2) && ((mixer & 32) != 0 || _noiseLevel))
        {
            sum += GetVolumeOutput(_registers[10], ref envLevel);
        }

        return sum / 3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetVolumeOutput(byte volume, ref int cachedEnvLevel)
    {
        if ((volume & 0x10) != 0)
        {
            if (cachedEnvLevel < 0)
            {
                cachedEnvLevel = GetEnvelopeLevel(_envelopeProgress);
            }

            return _levelOutput[cachedEnvLevel];
        }

        int fixedLevel = volume & 0x0F;
        if (_variant == AyVariant.Ym2149 && fixedLevel != 0)
        {
            fixedLevel = fixedLevel * 2 + 1;
        }

        return _levelOutput[fixedLevel];
    }

    private int GetEnvelopeLevel(long progress)
    {
        var maximum = EnvelopeMaximum;
        var shape = _registers[13] & 0x0F;
        var cycleLength = maximum + 1;
        var continuing = (shape & 8) != 0;
        var attack = (shape & 4) != 0;
        var alternate = (shape & 2) != 0;
        var hold = (shape & 1) != 0;
        if (!continuing)
        {
            if (progress >= cycleLength) return 0;
            return (int)(attack ? progress : maximum - progress);
        }
        if (!hold)
        {
            if (alternate && shape is 10 or 14)
            {
                // Trójkąt: rampa w jedną stronę przez pełne maximum+1 kroków, potem w drugą (okres = 2 × cycleLength).
                var trianglePhase = (int)(progress % (2 * cycleLength));
                if (trianglePhase < cycleLength) return attack ? trianglePhase : maximum - trianglePhase;
                var back = trianglePhase - cycleLength;
                return attack ? maximum - back : back;
            }
            var phase = (int)(progress % cycleLength);
            return attack ? phase : maximum - phase;
        }
        var end = progress >= cycleLength;
        var clamped = end ? maximum : (int)progress;
        if (shape is 11 or 13) return end ? maximum : (attack ? clamped : maximum - clamped);
        if (shape == 15) return end ? 0 : clamped;
        return end ? 0 : maximum - clamped;
    }
}
