using WpfApp4.Emu.Abstractions;
using System.Text.Json;

namespace WpfApp4.Emu.Devices.Sid;

/// <summary>Wariant analogowy układu SID (dobór zakresu filtra).</summary>
public enum SidModel
{
    Mos6581,
    Mos8580,
}

/// <summary>
/// Próbkowy model MOS 6581/8580 SID: trzy oscylatory (trójkąt, piła, prostokąt, szum, kombinacje), synchronizacja i modulacja kołowa, obwiednie ADSR z licznikiem wykładniczym,
/// odczyty OSC3/ENV3/POT oraz przybliżony filtr stanu (LP/BP/HP z rezonansem). Nie jest emulacją analogową reSID.
/// Przeniesiony z projektu c64 (Emulator.Chips.Sid) autora; zegar taktuje <see cref="Advance"/>, a próbki audio trafiają do pierścienia czytanego przez <see cref="ReadSamples"/>.
/// </summary>
public sealed class Mos6581Sid : IMemoryMapped, IAudioStreamSource
{
    /// <summary>Zegar PAL C64 w hercach.</summary>
    public const double PalClockHz = 985_248.0; // zgodne z C64RegionTiming.Pal (sprawdza test)

    /// <summary>Zegar NTSC C64 w hercach.</summary>
    public const double NtscClockHz = 1_022_727.0; // zgodne z C64RegionTiming.Ntsc (sprawdza test)

    /// <summary>Liczba taktów między próbkami zewnętrznych wejść POT.</summary>
    public const int PotentiometerSamplePeriod = 512;

    private const int RingCapacity = 1 << 15;

    private static readonly ushort[] EnvelopePeriods = [9, 32, 63, 95, 149, 220, 267, 313, 392, 977, 1954, 3126, 3907, 11720, 19532, 31251];
    private readonly byte[] _registers = new byte[29];
    private readonly uint[] _phase = new uint[3];
    private readonly ushort[] _oscillator = new ushort[3];
    private readonly uint[] _lfsr = [0x7FFFF8, 0x7FFFF8, 0x7FFFF8];
    private readonly bool[] _previousNoiseClock = new bool[3];
    private readonly bool[] _previousGate = new bool[3];
    private readonly byte[] _envelope = new byte[3];
    private readonly ushort[] _envelopeCounter = new ushort[3];
    private readonly byte[] _exponentialCounter = new byte[3];
    private readonly byte[] _exponentialPeriod = [1, 1, 1];
    private readonly EnvelopeState[] _envelopeState = new EnvelopeState[3];
    private readonly short[] _ring = new short[RingCapacity];
    private readonly object _ringGate = new();
    private int _ringRead, _ringCount;
    private byte _potInputX = 0xFF, _potInputY = 0xFF, _potX = 0xFF, _potY = 0xFF;
    private int _potSampleCycles;
    private float _lowPass, _bandPass;
    private double _sampleAccumulator;
    private short _lastSample;
    // Wyjścia oscylatorów są czystą funkcją stanu (faza, LFSR, rejestry), więc liczymy je leniwie: dopiero gdy ktoś ich potrzebuje
    // (próbka, OSC3, RawOscillator) albo tuż przed zapisem rejestru — wynik jest identyczny jak przy liczeniu w każdym takcie.
    private bool _oscillatorsStale;

    private enum EnvelopeState : byte { Release, Attack, Decay, Sustain }

    public Mos6581Sid(SidModel model = SidModel.Mos6581, double? clockHz = null, int sampleRate = 44_100)
    {
        Model = model;
        ClockHz = clockHz ?? PalClockHz;
        SampleRate = sampleRate;
    }

    public SidModel Model { get; set; }

    /// <summary>Zegar phi2 (przeliczenie częstotliwości oscylatora i takt próbkowania).</summary>
    public double ClockHz { get; set; }

    /// <summary>Częstotliwość próbkowania wyjścia audio.</summary>
    public int SampleRate { get; }

    public string Name => $"SID {Model}";

    public byte Read(uint offset) => (offset & 0x1F) switch
    {
        0x19 => _potX,
        0x1A => _potY,
        0x1B => (byte)(Oscillator(2) >> 4),
        0x1C => _envelope[2],
        _ => 0,
    };

    public void Write(uint offset, byte value)
    {
        offset &= 0x1F;
        if (offset >= _registers.Length || offset is 0x19 or 0x1A or 0x1B or 0x1C) return;
        RefreshOscillators();
        _registers[offset] = value;
    }

    /// <summary>Podaje już zdigitalizowane wejścia POT (konwersja analogowa należy do hosta, np. pad).</summary>
    public void SetPotentiometerInput(byte x, byte y)
    {
        _potInputX = x;
        _potInputY = y;
    }

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Clear(_phase);
        Array.Clear(_oscillator);
        _oscillatorsStale = false;
        Array.Fill(_lfsr, 0x7FFFF8u);
        Array.Clear(_previousNoiseClock);
        Array.Clear(_previousGate);
        Array.Clear(_envelope);
        Array.Clear(_envelopeCounter);
        Array.Clear(_exponentialCounter);
        Array.Fill(_exponentialPeriod, (byte)1);
        Array.Clear(_envelopeState);
        _potX = _potY = 0xFF;
        _potSampleCycles = 0;
        _lowPass = _bandPass = 0;
        _sampleAccumulator = 0;
        lock (_ringGate) { _ringRead = _ringCount = 0; }
    }

    public Mos6581SidState CaptureState()
    {
        lock (_ringGate)
            return new Mos6581SidState(Mos6581SidState.CurrentVersion, Model, SampleRate, ClockHz,
                (byte[])_registers.Clone(), (uint[])_phase.Clone(), (ushort[])_oscillator.Clone(), (uint[])_lfsr.Clone(),
                (bool[])_previousNoiseClock.Clone(), (bool[])_previousGate.Clone(), (byte[])_envelope.Clone(), (ushort[])_envelopeCounter.Clone(),
                (byte[])_exponentialCounter.Clone(), (byte[])_exponentialPeriod.Clone(), _envelopeState.Select(static state => (byte)state).ToArray(),
                (short[])_ring.Clone(), _ringRead, _ringCount, _potInputX, _potInputY, _potX, _potY,
                _potSampleCycles, _lowPass, _bandPass, _sampleAccumulator, _lastSample, _oscillatorsStale);
    }

    public byte[] SerializeState() => JsonSerializer.SerializeToUtf8Bytes(CaptureState());

    public void RestoreState(Mos6581SidState state)
    {
        ValidateState(state);
        state.Registers.CopyTo(_registers, 0);
        state.Phase.CopyTo(_phase, 0);
        state.Oscillator.CopyTo(_oscillator, 0);
        state.Lfsr.CopyTo(_lfsr, 0);
        state.PreviousNoiseClock.CopyTo(_previousNoiseClock, 0);
        state.PreviousGate.CopyTo(_previousGate, 0);
        state.Envelope.CopyTo(_envelope, 0);
        state.EnvelopeCounter.CopyTo(_envelopeCounter, 0);
        state.ExponentialCounter.CopyTo(_exponentialCounter, 0);
        state.ExponentialPeriod.CopyTo(_exponentialPeriod, 0);
        for (var index = 0; index < 3; index++) _envelopeState[index] = (EnvelopeState)state.EnvelopeState[index];
        _potInputX = state.PotInputX; _potInputY = state.PotInputY; _potX = state.PotX; _potY = state.PotY;
        _potSampleCycles = state.PotSampleCycles;
        _lowPass = state.LowPass; _bandPass = state.BandPass; _sampleAccumulator = state.SampleAccumulator;
        _lastSample = state.LastSample; _oscillatorsStale = state.OscillatorsStale; ClockHz = state.ClockHz;
        lock (_ringGate)
        {
            state.Ring.CopyTo(_ring, 0);
            _ringRead = state.RingRead;
            _ringCount = state.RingCount;
        }
    }

    public void ValidateState(Mos6581SidState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != Mos6581SidState.CurrentVersion || state.Model != Model || state.SampleRate != SampleRate
            || !double.IsFinite(state.ClockHz) || state.ClockHz <= 0
            || state.Registers.Length != _registers.Length || state.Phase.Length != 3 || state.Oscillator.Length != 3 || state.Lfsr.Length != 3
            || state.PreviousNoiseClock.Length != 3 || state.PreviousGate.Length != 3 || state.Envelope.Length != 3 || state.EnvelopeCounter.Length != 3
            || state.ExponentialCounter.Length != 3 || state.ExponentialPeriod.Length != 3 || state.EnvelopeState.Length != 3
            || state.EnvelopeState.Any(static value => value > (byte)EnvelopeState.Sustain)
            || state.Ring.Length != RingCapacity || state.RingRead is < 0 or >= RingCapacity || state.RingCount is < 0 or > RingCapacity
            || state.PotSampleCycles is < 0 or >= PotentiometerSamplePeriod || !float.IsFinite(state.LowPass) || !float.IsFinite(state.BandPass)
            || !double.IsFinite(state.SampleAccumulator) || state.SampleAccumulator < 0 || state.SampleAccumulator >= state.ClockHz)
            throw new ArgumentException("Nieprawidlowy stan SID lub niezgodny model ukladu.", nameof(state));
    }

    public void RestoreSerializedState(ReadOnlySpan<byte> state) =>
        RestoreState(JsonSerializer.Deserialize<Mos6581SidState>(state) ?? throw new ArgumentException("Nieprawidlowy stan SID.", nameof(state)));

    /// <summary>Taktuje układ o <paramref name="cycles"/> cykli phi2 i odkłada próbki audio w pierścieniu.</summary>
    public void Advance(long cycles)
    {
        for (long cycle = 0; cycle < cycles; cycle++)
        {
            Tick();
            _sampleAccumulator += SampleRate;
            if (_sampleAccumulator >= ClockHz)
            {
                _sampleAccumulator -= ClockHz;
                Push(RenderSample());
            }
        }
    }

    /// <summary>Kopiuje gotowe próbki do <paramref name="destination"/>; brakujące uzupełnia ostatnią wartością (bez trzasków). Zwraca liczbę prawdziwych próbek.</summary>
    public int ReadSamples(Span<short> destination)
    {
        int copied;
        lock (_ringGate)
        {
            copied = Math.Min(destination.Length, _ringCount);
            for (var index = 0; index < copied; index++)
                destination[index] = _ring[(_ringRead + index) % RingCapacity];
            _ringRead = (_ringRead + copied) % RingCapacity;
            _ringCount -= copied;
            if (copied > 0) _lastSample = destination[copied - 1];
        }
        destination[copied..].Fill(_lastSample);
        return copied;
    }

    private void Push(short sample)
    {
        lock (_ringGate)
        {
            if (_ringCount == RingCapacity) { _ringRead = (_ringRead + 1) % RingCapacity; _ringCount--; } // konsument nie nadąża: gubimy najstarszą
            _ring[(_ringRead + _ringCount) % RingCapacity] = sample;
            _ringCount++;
        }
    }

    /// <summary>Jeden takt phi2 wszystkich trzech głosów.</summary>
    public void Tick()
    {
        var previousMsb0 = (_phase[0] >> 23) & 1;
        var previousMsb1 = (_phase[1] >> 23) & 1;
        var previousMsb2 = (_phase[2] >> 23) & 1;

        for (var voice = 0; voice < 3; voice++)
        {
            var baseRegister = voice * 7;
            var control = _registers[baseRegister + 4];
            var frequency = (uint)(_registers[baseRegister] | (_registers[baseRegister + 1] << 8));
            _phase[voice] = (control & 0x08) != 0 ? 0 : (_phase[voice] + frequency) & 0xFFFFFF;
        }

        for (var voice = 0; voice < 3; voice++)
        {
            if ((_registers[voice * 7 + 4] & 0x02) == 0) continue;
            var source = voice == 0 ? 2 : voice - 1;
            var previousMsb = source switch { 0 => previousMsb0, 1 => previousMsb1, _ => previousMsb2 };
            if (previousMsb == 0 && ((_phase[source] >> 23) & 1) != 0) _phase[voice] = 0;
        }

        for (var voice = 0; voice < 3; voice++)
        {
            ClockNoise(voice);
            TickEnvelope(voice);
        }

        _oscillatorsStale = true;
        if (++_potSampleCycles >= PotentiometerSamplePeriod)
        {
            _potSampleCycles = 0;
            _potX = _potInputX;
            _potY = _potInputY;
        }
    }

    /// <summary>Jedna próbka audio z ostatniego stanu taktowania (z filtrem i głośnością).</summary>
    public short RenderSample()
    {
        RefreshOscillators();
        var routing = (byte)(_registers[0x17] & 0x0F);
        var mode = (_registers[0x18] >> 4) & 7;
        var voiceThreeOff = (_registers[0x18] & 0x80) != 0;
        var volume = _registers[0x18] & 0x0F;
        float filtered = 0, dry = 0;
        for (var voice = 0; voice < 3; voice++)
        {
            if (voice == 2 && voiceThreeOff) continue;
            var value = (_oscillator[voice] - 0x800) * (_envelope[voice] / 255f);
            if ((routing & (1 << voice)) != 0) filtered += value; else dry += value;
        }
        if (mode != 0) filtered = Filter(filtered, (_registers[0x17] >> 4) & 0x0F, mode);
        else _lowPass = _bandPass = 0;
        var dcOffset = Model == SidModel.Mos6581 ? (volume - 8) * 256f : 0;
        var mix = (filtered + dry) * 8 * (volume / 15f) + dcOffset;
        return (short)Math.Clamp(mix, short.MinValue, short.MaxValue);
    }

    /// <summary>Przelicza częstotliwość w hercach na 16-bitowy rejestr FREQ.</summary>
    public int FrequencyForHz(double hz) => (int)Math.Clamp(Math.Round(hz * 16777216 / ClockHz), 0, 65535);

    /// <summary>Aktualny 12-bitowy wynik wybranego oscylatora (diagnostyka i testy).</summary>
    public ushort RawOscillator(int voice) => Oscillator(voice);

    /// <summary>Bieżąca wartość obwiedni głosu (0-255).</summary>
    public byte RawEnvelope(int voice) => _envelope[voice];

    /// <summary>Zapisany bajt rejestru (diagnostyka i testy).</summary>
    public byte RawRegister(int offset) => _registers[offset];

    // Odczyt bez zapisu stanu (bezpieczny także z wątku UI, np. podgląd OSC3 w demach).
    private ushort Oscillator(int voice) => _oscillatorsStale ? RenderWaveform(voice) : _oscillator[voice];

    private void RefreshOscillators()
    {
        if (!_oscillatorsStale) return;
        _oscillatorsStale = false;
        for (var voice = 0; voice < 3; voice++) _oscillator[voice] = RenderWaveform(voice);
    }

    private void ClockNoise(int voice)
    {
        var clock = ((_phase[voice] >> 19) & 1) != 0;
        if (clock && !_previousNoiseClock[voice])
        {
            var feedback = ((_lfsr[voice] >> 22) ^ (_lfsr[voice] >> 17)) & 1;
            _lfsr[voice] = ((_lfsr[voice] << 1) | feedback) & 0x7FFFFF;
        }
        _previousNoiseClock[voice] = clock;
    }

    private ushort RenderWaveform(int voice)
    {
        var offset = voice * 7;
        var control = _registers[offset + 4];
        if ((control & 0x08) != 0) return 0;
        var waveform = control >> 4;
        if (waveform == 0) return 0x800;
        var accumulator = _phase[voice];
        var pulseWidth = (uint)((_registers[offset + 2] | ((_registers[offset + 3] & 0x0F) << 8)) & 0xFFF);
        var source = voice == 0 ? 2 : voice - 1;
        var msb = (control & 0x04) != 0 ? ((accumulator ^ _phase[source]) >> 23) & 1 : (accumulator >> 23) & 1;
        var triangle = (ushort)(((msb != 0 ? ~accumulator : accumulator) >> 11) & 0xFFF);
        var saw = (ushort)((accumulator >> 12) & 0xFFF);
        var pulse = (ushort)((accumulator >> 12) < pulseWidth ? 0xFFF : 0);
        var selector = waveform & 7;
        if ((waveform & 8) == 0 && SidCombinedWaveforms.Applies(selector))
        {
            // Przebiegi łączone: tablice zmierzone/dopasowane do prawdziwych układów (SidCombinedWaveforms), nie czysty AND.
            if ((selector & 4) != 0 && pulse == 0) return 0;
            return SidCombinedWaveforms.Lookup(Model, selector, saw, (int)msb);
        }
        var noise = NoiseOutput(_lfsr[voice]);
        ushort result = 0xFFF;
        if ((waveform & 1) != 0) result &= triangle;
        if ((waveform & 2) != 0) result &= saw;
        if ((waveform & 4) != 0) result &= pulse;
        if ((waveform & 8) != 0) result &= noise;
        return result;
    }

    private static ushort NoiseOutput(uint state) => (ushort)(
        (((state >> 22) & 1) << 11) | (((state >> 20) & 1) << 10) | (((state >> 16) & 1) << 9) |
        (((state >> 13) & 1) << 8) | (((state >> 11) & 1) << 7) | (((state >> 7) & 1) << 6) |
        (((state >> 4) & 1) << 5) | (((state >> 2) & 1) << 4));

    private void TickEnvelope(int voice)
    {
        var offset = voice * 7;
        var gate = (_registers[offset + 4] & 1) != 0;
        if (gate != _previousGate[voice])
        {
            _envelopeState[voice] = gate ? EnvelopeState.Attack : EnvelopeState.Release;
            _previousGate[voice] = gate;
        }

        var state = _envelopeState[voice];
        if (state == EnvelopeState.Sustain) return;
        var rate = state switch
        {
            EnvelopeState.Attack => EnvelopePeriods[_registers[offset + 5] >> 4],
            EnvelopeState.Decay => EnvelopePeriods[_registers[offset + 5] & 0x0F],
            _ => EnvelopePeriods[_registers[offset + 6] & 0x0F],
        };
        _envelopeCounter[voice] = (ushort)((_envelopeCounter[voice] + 1) & 0x7FFF);
        if (_envelopeCounter[voice] != rate) return;
        _envelopeCounter[voice] = 0;
        if (_envelopeState[voice] == EnvelopeState.Attack)
        {
            if (_envelope[voice] < 255) _envelope[voice]++;
            if (_envelope[voice] == 255) { _envelopeState[voice] = EnvelopeState.Decay; _exponentialCounter[voice] = 0; }
            _exponentialPeriod[voice] = EnvelopePeriodFor(_envelope[voice]);
            return;
        }
        if (++_exponentialCounter[voice] < _exponentialPeriod[voice]) return;
        _exponentialCounter[voice] = 0;
        var sustain = (byte)((_registers[offset + 6] >> 4) * 0x11);
        if (_envelopeState[voice] == EnvelopeState.Decay)
        {
            if (_envelope[voice] > sustain) _envelope[voice]--;
            else _envelopeState[voice] = EnvelopeState.Sustain;
        }
        else if (_envelopeState[voice] == EnvelopeState.Release && _envelope[voice] > 0) _envelope[voice]--;
        _exponentialPeriod[voice] = EnvelopePeriodFor(_envelope[voice]);
    }

    private static byte EnvelopePeriodFor(byte envelope)
    {
        if (envelope > 0x5D) return 1;
        if (envelope > 0x36) return 2;
        if (envelope > 0x1A) return 4;
        if (envelope > 0x0E) return 8;
        if (envelope > 0x06) return 16;
        return envelope == 0 ? (byte)1 : (byte)30;
    }

    private float Filter(float input, int resonance, int mode)
    {
        var cutoff = ((_registers[0x16] << 3) | (_registers[0x15] & 7)) & 0x7FF;
        var cutoffHz = SidFilterCurve.CutoffHz(Model, cutoff);
        // ponytail: filtr liczy się na próbkach audio, nie na każdym takcie phi2; aktualizacja co takt wymagałaby osobnej pętli stanów filtra.
        var f = (float)(2 * Math.Sin(Math.PI * Math.Min(cutoffHz / SampleRate, 0.45)));
        var q = 1.414f - resonance * (1.3f / 15f);
        var highPass = input - _lowPass - q * _bandPass;
        _bandPass += f * highPass;
        _lowPass += f * _bandPass;
        float result = 0;
        if ((mode & 1) != 0) result += _lowPass;
        if ((mode & 2) != 0) result += _bandPass;
        if ((mode & 4) != 0) result += highPass;
        return result;
    }
}
