using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Ay;

public enum AyVariant { Ay38910, Ym2149 }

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
    // Wyjście kanału dla poziomu głośności 0..max (Math.Pow tylko raz, przy tworzeniu układu).
    private readonly int[] _levelOutput;
    private readonly long[] _toneCounters = new long[3];
    private readonly bool[] _toneLevels = new bool[3];
    private int _noisePeriodCounter;
    private uint _noiseLfsr = 1;
    private bool _noiseLevel = true;
    private long _envelopeCycleCounter;
    private int _envelopeProgress;
    private byte _selectedRegister;
    private int _dividerCounter;
    private double _sampleCycles;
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
        for (long cycle = 0; cycle < cycles; cycle++)
        {
            if (++_dividerCounter >= _clockDivider) { _dividerCounter = 0; TickGenerators(); }
            _sampleCycles += SampleRateHz;
            if (_sampleCycles >= _clockHz)
            {
                _sampleCycles -= _clockHz;
                _output = MixOutput();
                Pcm?.Write((short)_output);
            }
        }
    }

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Fill(_tonePeriods, 1);
        _noisePeriod = _envelopePeriod = 1;
        Array.Clear(_toneCounters);
        Array.Clear(_toneLevels);
        _noisePeriodCounter = 0;
        _noiseLfsr = 1;
        _noiseLevel = true;
        _envelopeCycleCounter = 0;
        _envelopeProgress = 0;
        _selectedRegister = 0;
        _dividerCounter = 0;
        _sampleCycles = 0;
        _output = 0;
        Pcm?.Clear();
    }

    public int ChannelOutput(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, 3);
        var mixer = _registers[7];
        var passesTone = (mixer & (1 << channel)) != 0 || _toneLevels[channel];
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
        if (index <= 5) { var channel = index >> 1; _tonePeriods[channel] = Math.Max(1, _registers[channel * 2] | ((_registers[channel * 2 + 1] & 0x0F) << 8)); }
        else if (index == 6) _noisePeriod = Math.Max(1, value & 0x1F);
        else if (index is 11 or 12) _envelopePeriod = Math.Max(1, _registers[11] | (_registers[12] << 8));
        if (index == 13) { _envelopeProgress = 0; _envelopeCycleCounter = 0; }
        if (index == 7)
        {
            if ((_registers[7] & 0x40) != 0) PortAOutput?.Invoke(_registers[14]);
            if ((_registers[7] & 0x80) != 0) PortBOutput?.Invoke(_registers[15]);
        }
        if (index == 14 && (_registers[7] & 0x40) != 0) PortAOutput?.Invoke(value);
        if (index == 15 && (_registers[7] & 0x80) != 0) PortBOutput?.Invoke(value);
    }

    private void TickGenerators()
    {
        for (var channel = 0; channel < 3; channel++)
        {
            if (++_toneCounters[channel] >= 8L * _tonePeriods[channel]) { _toneCounters[channel] = 0; _toneLevels[channel] = !_toneLevels[channel]; }
        }
        if (++_noisePeriodCounter >= 16 * _noisePeriod)
        {
            _noisePeriodCounter = 0;
            var feedback = (_noiseLfsr ^ (_noiseLfsr >> 3)) & 1;
            _noiseLfsr = (_noiseLfsr >> 1) | (feedback << 16);
            _noiseLevel = (_noiseLfsr & 1) != 0;
        }
        var cyclesPerEnvelopeStep = (_variant == AyVariant.Ym2149 ? 8L : 16L) * _envelopePeriod;
        if (++_envelopeCycleCounter >= cyclesPerEnvelopeStep) { _envelopeCycleCounter = 0; _envelopeProgress++; }
    }

    private int MixOutput() => (ChannelOutput(0) + ChannelOutput(1) + ChannelOutput(2)) / 3;

    private int GetEnvelopeLevel(int progress)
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
            return attack ? progress : maximum - progress;
        }
        if (!hold)
        {
            if (alternate && shape is 10 or 14)
            {
                // Trójkąt: rampa w jedną stronę przez pełne maximum+1 kroków, potem w drugą (okres = 2 × cycleLength).
                var trianglePhase = progress % (2 * cycleLength);
                if (trianglePhase < cycleLength) return attack ? trianglePhase : maximum - trianglePhase;
                var back = trianglePhase - cycleLength;
                return attack ? maximum - back : back;
            }
            var phase = progress % cycleLength;
            return attack ? phase : maximum - phase;
        }
        var end = progress >= cycleLength;
        if (shape is 11 or 13) return end ? maximum : (attack ? Math.Min(progress, maximum) : maximum - Math.Min(progress, maximum));
        if (shape == 15) return end ? 0 : Math.Min(progress, maximum);
        return end ? 0 : maximum - Math.Min(progress, maximum);
    }
}
