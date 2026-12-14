using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Music.AdLib;

public sealed record AdLibOpl2State(
    long ClockHz, byte[] Registers, uint[] Phases, int[] Attenuation, byte[] EnvelopeStates, double[] EnvelopeAccumulators,
    bool[] Keyed, int[] Output, int[] Levels, int[] Feedback1, int[] Feedback2, byte Address,
    int Timer1Cycles, int Timer2Cycles, int Timer1Remaining, int Timer2Remaining, bool Timer1Flag, bool Timer2Flag,
    int VibratoCounter, int TremoloCounter, uint Noise, short LastSample, long ChipRemainder,
    double OutputTime, double ChipTime, double PreviousChipSample, bool Enabled);

/// <summary>
/// AdLib: Yamaha YM3812 (OPL2), 9 kanałów FM z dwoma operatorami albo 6 kanałów + 5 instrumentów perkusyjnych.
/// Rdzeń odtwarza budowę układu: tablice log-sin i exp, 18 operatorów z generatorem fazy (mnożnik, vibrato), generatorem obwiedni
/// (attack/decay/sustain/release, KSR, KSL, TL, tremolo), 4 kształty fali, sprzężenie zwrotne modulatora i szum perkusji.
/// Układ liczy własne 49 716 Hz (zegar 14,318 MHz / 288); wyjście jest próbkowane liniowo do <see cref="OutputSampleRate"/>.
/// </summary>
public class AdLibOpl2(long clockHz = 4_772_727) : IPortMapped, IAudioStreamSource
{
    public const int OutputSampleRate = 44_100;
    public const double ChipSampleRate = 49_716d;
    private const int BufferedSamples = 16_384;

    private enum EgState : byte { Off, Attack, Decay, Sustain, Release }

    private static readonly int[] OperatorOffset = [0, 1, 2, 3, 4, 5, 8, 9, 10, 11, 12, 13, 16, 17, 18, 19, 20, 21];
    private static readonly int[] ModulatorOfChannel = [0, 1, 2, 6, 7, 8, 12, 13, 14];
    private static readonly int[] ChannelOfOperator = [0, 1, 2, 0, 1, 2, 3, 4, 5, 3, 4, 5, 6, 7, 8, 6, 7, 8];
    private static readonly int[] MultiplierTable = [1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30]; // podwojone: 0 => 0,5
    private static readonly int[] KslRom = [0, 32, 40, 45, 48, 51, 53, 55, 56, 58, 59, 60, 61, 62, 63, 64];
    private static readonly int[] KslShift = [8, 1, 2, 0];
    private static readonly int[] VibratoPattern = [0, 1, 2, 1, 0, -1, -2, -1];
    private static readonly short[] LogSin = new short[256];
    private static readonly short[] ExpRom = new short[256];
    private static readonly double[] EgUnitsPerSample = new double[64]; // zmiana tłumienia (jednostki 0,1875 dB) na próbkę dla efektywnej szybkości 0-63

    static AdLibOpl2()
    {
        for (var i = 0; i < 256; i++)
        {
            LogSin[i] = (short)Math.Round(-Math.Log2(Math.Sin((i + 0.5) * Math.PI / 512)) * 256);
            ExpRom[i] = (short)Math.Round((Math.Pow(2, (255 - i) / 256d) - 1) * 1024);
        }
        // Czas pełnego zaniku (0-96 dB) rośnie dwukrotnie na każdy spadek rate_hi o 1: rate_hi = 1 => ok. 39,3 s, a 4 podszybkości (rate_lo)
        // dają 4/8, 5/8, 6/8, 7/8 jednostki na krok licznika.
        for (var rate = 4; rate < 64; rate++)
            EgUnitsPerSample[rate] = (4 + (rate & 3)) / 8d * Math.Pow(2, (rate >> 2) - 12);
    }

    private readonly long _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
    private readonly byte[] _registers = new byte[256];
    private readonly PcmRing _pcm = new(BufferedSamples);

    // Stan operatorów (indeks 0-17)
    private readonly uint[] _phase = new uint[18];
    private readonly int[] _attenuation = Enumerable.Repeat(0x1FF, 18).ToArray();
    private readonly EgState[] _state = new EgState[18];
    private readonly double[] _egAccumulator = new double[18];
    private readonly bool[] _keyed = new bool[18];
    private readonly int[] _output = new int[18];
    private readonly int[] _levels = new int[18];
    private readonly int[] _feedback1 = new int[9];
    private readonly int[] _feedback2 = new int[9];

    private byte _address;
    private int _timer1Cycles, _timer2Cycles, _timer1Remaining, _timer2Remaining;
    private bool _timer1Flag, _timer2Flag;
    private int _vibratoCounter, _tremoloCounter;
    private uint _noise = 1;
    private short _lastSample;
    private long _chipRemainder;      // zegar układu: reszta cykli CPU * 49716
    private double _outputTime;       // czas następnej próbki wyjściowej w próbkach układu
    private double _chipTime;         // licznik próbek układu
    private double _previousChipSample;

    public virtual string Name => "AdLib YM3812";

    /// <summary>Para portów 388h/389h; Sound Blaster rozszerza to o własny zakres.</summary>
    public virtual IReadOnlyList<PortRange> Ports => [new(0x388, 0x389)];
    public int SampleRate => OutputSampleRate;
    public bool Enabled { get; set; } = true;

    public AdLibOpl2State CaptureState() => new(_clockHz, (byte[])_registers.Clone(), (uint[])_phase.Clone(),
        (int[])_attenuation.Clone(), _state.Select(static value => (byte)value).ToArray(), (double[])_egAccumulator.Clone(),
        (bool[])_keyed.Clone(), (int[])_output.Clone(), (int[])_levels.Clone(), (int[])_feedback1.Clone(), (int[])_feedback2.Clone(),
        _address, _timer1Cycles, _timer2Cycles, _timer1Remaining, _timer2Remaining, _timer1Flag, _timer2Flag,
        _vibratoCounter, _tremoloCounter, _noise, _lastSample, _chipRemainder, _outputTime, _chipTime, _previousChipSample, Enabled);

    public static void ValidateState(AdLibOpl2State state, long clockHz)
    {
        if (state.ClockHz != clockHz || state.Registers.Length != 256 || state.Phases.Length != 18 || state.Attenuation.Length != 18
            || state.EnvelopeStates.Length != 18 || state.EnvelopeStates.Any(static value => value > (byte)EgState.Release)
            || state.EnvelopeAccumulators.Length != 18 || state.EnvelopeAccumulators.Any(static value => !double.IsFinite(value))
            || state.Keyed.Length != 18 || state.Output.Length != 18 || state.Levels.Length != 18
            || state.Feedback1.Length != 9 || state.Feedback2.Length != 9 || state.Attenuation.Any(static value => value is < 0 or > 0x1FF)
            || state.Phases.Any(static value => value > 0xFFFFF) || state.Timer1Cycles < 0 || state.Timer2Cycles < 0
            || state.Timer1Remaining < 0 || state.Timer2Remaining < 0 || state.ChipRemainder < 0 || state.ChipRemainder >= clockHz
            || state.VibratoCounter is < 0 or > 0x1FFF || state.TremoloCounter is < 0 or >= 210 * 64
            || state.Noise is 0 or > 0x7FFFFF || !double.IsFinite(state.OutputTime) || !double.IsFinite(state.ChipTime)
            || !double.IsFinite(state.PreviousChipSample) || state.OutputTime < 0 || state.ChipTime < 0)
            throw new InvalidDataException("Stan YM3812 ma inną częstotliwość lub nieprawidłowy stan.");
    }

    public void RestoreState(AdLibOpl2State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state, _clockHz);
        state.Registers.CopyTo(_registers, 0);
        state.Phases.CopyTo(_phase, 0);
        state.Attenuation.CopyTo(_attenuation, 0);
        for (var i = 0; i < _state.Length; i++) _state[i] = (EgState)state.EnvelopeStates[i];
        state.EnvelopeAccumulators.CopyTo(_egAccumulator, 0);
        state.Keyed.CopyTo(_keyed, 0);
        state.Output.CopyTo(_output, 0);
        state.Levels.CopyTo(_levels, 0);
        state.Feedback1.CopyTo(_feedback1, 0);
        state.Feedback2.CopyTo(_feedback2, 0);
        _address = state.Address;
        _timer1Cycles = state.Timer1Cycles;
        _timer2Cycles = state.Timer2Cycles;
        _timer1Remaining = state.Timer1Remaining;
        _timer2Remaining = state.Timer2Remaining;
        _timer1Flag = state.Timer1Flag;
        _timer2Flag = state.Timer2Flag;
        _vibratoCounter = state.VibratoCounter;
        _tremoloCounter = state.TremoloCounter;
        _noise = state.Noise;
        _lastSample = state.LastSample;
        _chipRemainder = state.ChipRemainder;
        _outputTime = state.OutputTime;
        _chipTime = state.ChipTime;
        _previousChipSample = state.PreviousChipSample;
        Enabled = state.Enabled;
        _pcm.Clear();
    }

    public virtual byte In(ushort port) => port == 0x388 ? Status : (byte)0xFF;

    public byte Status => (byte)(0x06 | (_timer1Flag ? 0x40 : 0) | (_timer2Flag ? 0x20 : 0) | ((_timer1Flag && (_registers[4] & 0x40) == 0 || _timer2Flag && (_registers[4] & 0x20) == 0) ? 0x80 : 0));

    public virtual void Out(ushort port, byte value)
    {
        if (port == 0x388) _address = value;
        else if (port == 0x389) WriteRegister(_address, value);
    }

    private void WriteRegister(byte address, byte value)
    {
        // IRQ RESET (bit 7 rejestru 04h): kasuje tylko flagi statusu; pozostałe bity są ignorowane,
        // więc start timerów i maski z poprzedniego zapisu zostają bez zmian.
        if (address == 0x04 && (value & 0x80) != 0)
        {
            _timer1Flag = _timer2Flag = false;
            return;
        }
        _registers[address] = value;
        switch (address)
        {
            case 0x02: _timer1Cycles = (256 - value) * (int)Math.Round(_clockHz * 80 / 1_000_000d); break;
            case 0x03: _timer2Cycles = (256 - value) * (int)Math.Round(_clockHz * 320 / 1_000_000d); break;
            case 0x04:
                _timer1Remaining = (value & 1) != 0 ? Math.Max(1, _timer1Cycles) : 0;
                _timer2Remaining = (value & 2) != 0 ? Math.Max(1, _timer2Cycles) : 0;
                break;
            case >= 0xB0 and <= 0xB8:
            case 0xBD:
                UpdateKeys();
                break;
        }
    }

    private bool Rhythm => (_registers[0xBD] & 0x20) != 0;

    private void UpdateKeys()
    {
        var rhythm = Rhythm;
        for (var channel = 0; channel < 9; channel++)
        {
            var on = (_registers[0xB0 + channel] & 0x20) != 0;
            if (rhythm && channel >= 6) continue;
            SetKey(ModulatorOfChannel[channel], on);
            SetKey(ModulatorOfChannel[channel] + 3, on);
        }
        if (!rhythm) return;
        var drums = _registers[0xBD];
        var bass = (drums & 0x10) != 0;
        SetKey(12, bass); SetKey(15, bass);
        SetKey(13, (drums & 0x01) != 0);   // hi-hat
        SetKey(16, (drums & 0x08) != 0);   // werbel
        SetKey(14, (drums & 0x04) != 0);   // tom-tom
        SetKey(17, (drums & 0x02) != 0);   // talerz
    }

    private void SetKey(int op, bool on)
    {
        if (on == _keyed[op]) return;
        _keyed[op] = on;
        if (on) { _state[op] = EgState.Attack; _phase[op] = 0; }
        else if (_state[op] != EgState.Off) _state[op] = EgState.Release;
    }

    public virtual void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        AdvanceTimer(ref _timer1Remaining, _timer1Cycles, ref _timer1Flag, (int)Math.Min(int.MaxValue, cycles), 0x40);
        AdvanceTimer(ref _timer2Remaining, _timer2Cycles, ref _timer2Flag, (int)Math.Min(int.MaxValue, cycles), 0x20);
        if (cycles == 0) return;
        // próbki układu przypadające na ten odcinek czasu (dokładnie, bez dryfu)
        var scaled = cycles * 49_716L + _chipRemainder;
        var chipSamples = scaled / _clockHz;
        _chipRemainder = scaled % _clockHz;
        const double step = ChipSampleRate / OutputSampleRate;
        for (long n = 0; n < chipSamples; n++)
        {
            var sample = Enabled ? GenerateChipSample() : 0;
            _chipTime++;
            while (_outputTime < _chipTime)
            {
                var fraction = _outputTime - (_chipTime - 1);
                _pcm.Write((short)Math.Clamp(_previousChipSample + (sample - _previousChipSample) * fraction, short.MinValue, short.MaxValue));
                _outputTime += step;
            }
            _previousChipSample = sample;
        }
    }

    private static void AdvanceTimer(ref int remaining, int period, ref bool flag, int cycles, byte mask)
    {
        if (remaining == 0 || period == 0 || cycles == 0) return;
        remaining -= cycles;
        if (remaining > 0) return;
        flag = true;
        remaining = period - (-remaining % period);
    }

    private int Fnum(int channel) => _registers[0xA0 + channel] | ((_registers[0xB0 + channel] & 3) << 8);
    private int Block(int channel) => (_registers[0xB0 + channel] >> 2) & 7;

    private double GenerateChipSample()
    {
        // LFO: vibrato 6,1 Hz (osiem kroków po 1024 próbki), tremolo 3,7 Hz (trójkąt 0..105, krok co 64 próbki)
        _vibratoCounter = (_vibratoCounter + 1) & 0x1FFF;
        _tremoloCounter = (_tremoloCounter + 1) % (210 * 64);
        var vibratoPosition = _vibratoCounter >> 10;
        var tremoloStep = _tremoloCounter >> 6;
        var tremolo = (tremoloStep < 105 ? tremoloStep : 210 - tremoloStep) >> ((_registers[0xBD] & 0x80) != 0 ? 2 : 4);
        var deepVibrato = (_registers[0xBD] & 0x40) != 0;
        var waveSelect = (_registers[0x01] & 0x20) != 0;
        var noteSelect = (_registers[0x08] & 0x40) != 0;
        var rhythm = Rhythm;

        // generator szumu perkusji (LFSR 23-bitowy)
        var feedback = ((_noise >> 14) ^ _noise) & 1;
        _noise = (_noise >> 1) | (feedback << 22);
        var noiseBit = (int)(_noise & 1);

        // 1. faza i obwiednia wszystkich operatorów
        var attenuation = _levels;
        for (var op = 0; op < 18; op++)
        {
            var channel = ChannelOfOperator[op];
            var offset = OperatorOffset[op];
            var reg20 = _registers[0x20 + offset];
            var fnum = Fnum(channel);
            var block = Block(channel);

            // faza
            var fnumPhase = fnum;
            if ((reg20 & 0x40) != 0)
            {
                var range = (fnum >> 7) & 7;
                if ((vibratoPosition & 3) == 0) range = 0;
                else if ((vibratoPosition & 1) != 0) range >>= 1;
                if (!deepVibrato) range >>= 1;
                fnumPhase += (vibratoPosition & 4) != 0 ? -range : range;
            }
            var increment = (uint)(((fnumPhase << block) * MultiplierTable[reg20 & 0x0F]) >> 1);
            _phase[op] = (_phase[op] + increment) & 0xFFFFF;

            // obwiednia
            var ksv = (block << 1) | ((fnum >> (noteSelect ? 8 : 9)) & 1);
            var ks = (reg20 & 0x10) != 0 ? ksv : ksv >> 2;
            AdvanceEnvelope(op, offset, reg20, ks);

            // tłumienie całkowite (EG + TL + KSL + tremolo)
            var level = _attenuation[op] + ((_registers[0x40 + offset] & 0x3F) << 2);
            var kslBits = _registers[0x40 + offset] >> 6;
            var ksl = (KslRom[fnum >> 6] << 2) - ((8 - block) << 5);
            if (ksl > 0 && kslBits != 0) level += ksl >> KslShift[kslBits];
            if ((reg20 & 0x80) != 0) level += tremolo;
            attenuation[op] = Math.Min(level, 0x1FF);
        }

        // 2. wyjścia kanałów
        var mixed = 0;
        for (var channel = 0; channel < 9; channel++)
        {
            var modulator = ModulatorOfChannel[channel];
            var carrier = modulator + 3;
            if (rhythm && channel >= 7)
            {
                mixed += RhythmOutput(channel, attenuation, waveSelect, noiseBit);
                continue;
            }
            var connection = _registers[0xC0 + channel];
            var feedbackLevel = (connection >> 1) & 7;
            var feedbackPhase = feedbackLevel == 0 ? 0 : (_feedback1[channel] + _feedback2[channel]) >> (9 - feedbackLevel);
            var modOut = Sine(_registers[0xE0 + OperatorOffset[modulator]], (int)(_phase[modulator] >> 10) + feedbackPhase, attenuation[modulator], waveSelect);
            _feedback2[channel] = _feedback1[channel];
            _feedback1[channel] = modOut;
            _output[modulator] = modOut;
            int carOut;
            if ((connection & 1) != 0)
            {
                carOut = Sine(_registers[0xE0 + OperatorOffset[carrier]], (int)(_phase[carrier] >> 10), attenuation[carrier], waveSelect);
                _output[carrier] = carOut;
                mixed += modOut + carOut;
            }
            else
            {
                carOut = Sine(_registers[0xE0 + OperatorOffset[carrier]], (int)(_phase[carrier] >> 10) + (modOut >> 1), attenuation[carrier], waveSelect);
                _output[carrier] = carOut;
                mixed += carOut;
            }
        }
        return Math.Clamp(mixed * 3, short.MinValue, short.MaxValue);
    }

    /// <summary>Instrumenty perkusyjne kanałów 7 i 8 (hi-hat, werbel, tom-tom, talerz); każdy operator gra sam, bez modulacji.</summary>
    private int RhythmOutput(int channel, int[] attenuation, bool waveSelect, int noiseBit)
    {
        var hh = (int)(_phase[13] >> 10);
        var tc = (int)(_phase[17] >> 10);
        var rmXor = (((hh >> 2) ^ (hh >> 7)) | ((hh >> 3) ^ (tc >> 5)) | ((tc >> 3) ^ (tc >> 5))) & 1;
        int Voice(int op, int phase) => Sine(_registers[0xE0 + OperatorOffset[op]], phase, attenuation[op], waveSelect);
        if (channel == 7)
        {
            var hihat = Voice(13, (rmXor << 9) | ((rmXor ^ noiseBit) != 0 ? 0xD0 : 0x34));
            var bit8 = (hh >> 8) & 1;
            var snare = Voice(16, (bit8 << 9) | ((bit8 ^ noiseBit) << 8));
            return (hihat + snare) * 2;
        }
        var tom = Voice(14, (int)(_phase[14] >> 10));
        var cymbal = Voice(17, (rmXor << 9) | 0x80);
        return (tom + cymbal) * 2;
    }

    private void AdvanceEnvelope(int op, int offset, int reg20, int ks)
    {
        var reg60 = _registers[0x60 + offset];
        var reg80 = _registers[0x80 + offset];
        switch (_state[op])
        {
            case EgState.Off:
                return;
            case EgState.Attack:
            {
                var rate = EffectiveRate(reg60 >> 4, ks);
                if (rate >= 60) { _attenuation[op] = 0; _state[op] = EgState.Decay; return; }
                if (rate == 0) return;
                _egAccumulator[op] += EgUnitsPerSample[rate];
                while (_egAccumulator[op] >= 1)
                {
                    _egAccumulator[op] -= 1;
                    _attenuation[op] -= (_attenuation[op] * 3 >> 4) + 1; // przybliżenie wykładniczego narastania; AR=1 trwa ok. 2,8 s
                    if (_attenuation[op] <= 0) { _attenuation[op] = 0; _state[op] = EgState.Decay; break; }
                }
                return;
            }
            case EgState.Decay:
            {
                var sustainLevel = (reg80 >> 4) == 15 ? 0x1F0 : (reg80 >> 4) << 4;
                if (_attenuation[op] >= sustainLevel) { _state[op] = EgState.Sustain; return; }
                Descend(op, EffectiveRate(reg60 & 0x0F, ks), sustainLevel);
                if (_attenuation[op] >= sustainLevel) { _attenuation[op] = sustainLevel; _state[op] = EgState.Sustain; }
                return;
            }
            case EgState.Sustain:
                if ((reg20 & 0x20) == 0) Descend(op, EffectiveRate(reg80 & 0x0F, ks), 0x1FF); // bez EGT: sustain zanika z szybkością release
                return;
            default:
                Descend(op, EffectiveRate(reg80 & 0x0F, ks), 0x1FF);
                if (_attenuation[op] >= 0x1FF) _state[op] = EgState.Off;
                return;
        }
    }

    private static int EffectiveRate(int rate, int ks) => rate == 0 ? 0 : Math.Min(63, rate * 4 + ks);

    private void Descend(int op, int rate, int limit)
    {
        if (rate == 0) return;
        _egAccumulator[op] += EgUnitsPerSample[rate];
        var units = (int)_egAccumulator[op];
        if (units <= 0) return;
        _egAccumulator[op] -= units;
        _attenuation[op] = Math.Min(limit, _attenuation[op] + units);
    }

    /// <summary>Sinus z tablic układu: faza 10-bitowa, tłumienie w jednostkach 0,1875 dB, wynik ze znakiem (zakres do ±4084).</summary>
    private static int Sine(int waveform, int phase, int attenuation, bool waveSelect)
    {
        var wave = waveSelect ? waveform & 3 : 0;
        phase &= 0x3FF;
        var negative = (phase & 0x200) != 0;
        switch (wave)
        {
            case 1: if (negative) return 0; break;
            case 2: negative = false; break;
            case 3: negative = false; if ((phase & 0x100) != 0) return 0; break;
        }
        var index = (phase & 0x100) != 0 ? ~phase & 0xFF : phase & 0xFF;
        var level = LogSin[index] + (attenuation << 3);
        var shift = level >> 8;
        if (shift >= 13) return 0;
        var amplitude = ((ExpRom[level & 0xFF] + 1024) << 1) >> shift;
        return negative ? -amplitude : amplitude;
    }

    /// <summary>Diagnostyka bufora wyjściowego (nadpisane / brakujące próbki, zapełnienie).</summary>
    public virtual (long Dropped, long Missing, int Buffered) AudioStats => _pcm.Stats;

    public virtual int ReadSamples(Span<short> destination)
    {
        var count = _pcm.Read(destination);
        if (count > 0) _lastSample = destination[count - 1];
        if (count < destination.Length) destination[count..].Fill(_lastSample);
        return count;
    }

    public virtual void Reset()
    {
        Array.Clear(_registers); Array.Clear(_phase); Array.Fill(_attenuation, 0x1FF); Array.Clear(_state); Array.Clear(_egAccumulator);
        Array.Clear(_keyed); Array.Clear(_output); Array.Clear(_feedback1); Array.Clear(_feedback2);
        _address = 0; _timer1Cycles = _timer2Cycles = _timer1Remaining = _timer2Remaining = 0;
        _timer1Flag = _timer2Flag = false; _lastSample = 0; _chipRemainder = 0; _noise = 1;
        _vibratoCounter = _tremoloCounter = 0; _outputTime = _chipTime = 0; _previousChipSample = 0; _pcm.Clear();
    }

    private sealed class PcmRing(int capacity)
    {
        private readonly short[] _buffer = new short[capacity];
        private long _written;
        private long _read;
        private long _dropped;
        private long _missing;
        private readonly Lock _gate = new();

        private int CountUnsafe => (int)Math.Min(_written - _read, _buffer.Length);

        public void Write(short sample)
        {
            lock (_gate)
            {
                _buffer[(int)(_written % _buffer.Length)] = sample;
                _written++;
                if (_written - _read > _buffer.Length) { _read = _written - _buffer.Length; _dropped++; }
            }
        }

        public int Read(Span<short> destination)
        {
            lock (_gate)
            {
                var count = Math.Min(destination.Length, CountUnsafe);
                for (var i = 0; i < count; i++) destination[i] = _buffer[(int)((_read + i) % _buffer.Length)];
                _read += count;
                _missing += destination.Length - count;
                return count;
            }
        }

        public void Clear() { lock (_gate) _read = _written; }

        public (long Dropped, long Missing, int Buffered) Stats { get { lock (_gate) return (_dropped, _missing, CountUnsafe); } }
    }
}
