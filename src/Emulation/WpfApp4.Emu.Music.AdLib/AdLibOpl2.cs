using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Music.AdLib;

public sealed record AdLibOpl2State(
    long ClockHz, byte[] Registers, uint[] Phases, int[] Attenuation, byte[] EnvelopeStates, double[] EnvelopeAccumulators,
    bool[] Keyed, int[] Output, int[] Levels, int[] Feedback1, int[] Feedback2, byte Address,
    int Timer1Cycles, int Timer2Cycles, int Timer1Remaining, int Timer2Remaining, bool Timer1Flag, bool Timer2Flag,
    int VibratoCounter, int TremoloCounter, uint Noise, short LastSample, long ChipRemainder,
    double OutputTime, double ChipTime, double PreviousChipSample, bool Enabled,
    uint EnvelopeCounter = 0, bool[]? KeyStates = null, bool NeedsPrepare = true, int PrepareCount = 0,
    long Timer1Ticks = 0, long Timer2Ticks = 0, bool CsmPending = false, uint NativeClocks = 0);

/// <summary>
/// AdLib: Yamaha YM3812 (OPL2), 9 kanałów FM z dwoma operatorami albo 6 kanałów + 5 instrumentów perkusyjnych.
/// Rdzeń odtwarza budowę układu: tablice log-sin i exp, 18 operatorów z generatorem fazy (mnożnik, vibrato), generatorem obwiedni
/// (attack/decay/sustain/release, KSR, KSL, TL, tremolo), 4 kształty fali, sprzężenie zwrotne modulatora i szum perkusji.
/// Układ liczy własne 49 716 Hz (zegar 14,318 MHz / 288); wyjście jest próbkowane liniowo do <see cref="OutputSampleRate"/>.
/// </summary>
public partial class AdLibOpl2(long clockHz = 4_772_727) : IPortMapped, IBufferedAudioStreamSource, IPcmWriteDiagnosticsSource
{
    public const int OutputSampleRate = 44_100;
    public const double ChipSampleRate = 3_579_545d / 72;
    private const int BufferedSamples = 16_384;

    private enum EgState : byte { Off, Attack, Decay, Sustain, Release }

    private static readonly int[] OperatorOffset = [0, 1, 2, 3, 4, 5, 8, 9, 10, 11, 12, 13, 16, 17, 18, 19, 20, 21];
    private static readonly int[] ModulatorOfChannel = [0, 1, 2, 6, 7, 8, 12, 13, 14];
    private static readonly int[] ChannelOfOperator = [0, 1, 2, 0, 1, 2, 3, 4, 5, 3, 4, 5, 6, 7, 8, 6, 7, 8];
    private static readonly int[] MultiplierTable = [1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30]; // podwojone: 0 => 0,5
    private readonly long _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
    private readonly byte[] _registers = new byte[256];
    private readonly PcmRing _pcm = new(BufferedSamples);

    // Stan operatorów (indeks 0-17)
    private readonly uint[] _phase = new uint[18];
    private readonly int[] _attenuation = Enumerable.Repeat(0x3FF, 18).ToArray();
    private readonly EgState[] _state = Enumerable.Repeat(EgState.Release, 18).ToArray();
    private readonly double[] _egAccumulator = new double[18];
    private readonly bool[] _keyed = new bool[18];
    private readonly bool[] _keyState = new bool[18];
    private readonly OperatorCache[] _operatorCache = new OperatorCache[18];
    private uint _envelopeCounter;
    private uint _nativeClocks;
    private bool _needsPrepare = true;
    private bool _csmPending;
    private int _prepareCount;
    private readonly int[] _output = new int[18];
    private readonly int[] _levels = new int[18];
    private readonly int[] _feedback1 = new int[9];
    private readonly int[] _feedback2 = new int[9];

    private byte _address;
    private long _timer1Ticks, _timer2Ticks;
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
    public virtual int AvailableSamples => _pcm.Stats.Buffered;
    public void SetPcmWriteDiagnostics(bool enabled, bool reset) => _pcm.SetWriteDiagnosticsEnabled(enabled, reset);
    public PcmWriteDiagnostics GetPcmWriteDiagnostics() => _pcm.GetWriteDiagnostics();
    public bool Enabled { get; set; } = true;

    public AdLibOpl2State CaptureState() => new(_clockHz, (byte[])_registers.Clone(), (uint[])_phase.Clone(),
        (int[])_attenuation.Clone(), _state.Select(static value => (byte)value).ToArray(), (double[])_egAccumulator.Clone(),
        (bool[])_keyed.Clone(), (int[])_output.Clone(), (int[])_levels.Clone(), (int[])_feedback1.Clone(), (int[])_feedback2.Clone(),
        _address, CpuCycles(TimerPeriod(0)), CpuCycles(TimerPeriod(1)), CpuCycles(_timer1Ticks), CpuCycles(_timer2Ticks), _timer1Flag, _timer2Flag,
        _vibratoCounter, _tremoloCounter, _noise, _lastSample, _chipRemainder, _outputTime, _chipTime, _previousChipSample, Enabled,
        _envelopeCounter, (bool[])_keyState.Clone(), _needsPrepare, _prepareCount, _timer1Ticks, _timer2Ticks, _csmPending, _nativeClocks);

    public static void ValidateState(AdLibOpl2State state, long clockHz)
    {
        if (state.ClockHz != clockHz || state.Registers.Length != 256 || state.Phases.Length != 18 || state.Attenuation.Length != 18
            || state.EnvelopeStates.Length != 18 || state.EnvelopeStates.Any(static value => value > (byte)EgState.Release)
            || state.EnvelopeAccumulators.Length != 18 || state.EnvelopeAccumulators.Any(static value => !double.IsFinite(value))
            || state.Keyed.Length != 18 || state.Output.Length != 18 || state.Levels.Length != 18
            || state.Feedback1.Length != 9 || state.Feedback2.Length != 9 || state.Attenuation.Any(static value => value is < 0 or > 0x3FF)
            || (state.KeyStates is null ? state.Phases.Any(static value => value > 0xFFFFF) : state.KeyStates.Length != 18)
            || state.PrepareCount is < 0 or > 4096 || state.Timer1Cycles < 0 || state.Timer2Cycles < 0
            || state.Timer1Remaining < 0 || state.Timer2Remaining < 0 || state.Timer1Ticks < 0 || state.Timer2Ticks < 0
            || state.ChipRemainder < 0 || state.ChipRemainder >= clockHz * (state.KeyStates is null ? 1 : 72)
            || state.VibratoCounter is < 0 or > 0x1FFF || state.TremoloCounter is < 0 or >= 210 * 64
            || state.Noise is 0 or > 0xFFFFFF || !double.IsFinite(state.OutputTime) || !double.IsFinite(state.ChipTime)
            || !double.IsFinite(state.PreviousChipSample) || state.OutputTime < 0 || state.ChipTime < 0)
            throw new InvalidDataException("Stan YM3812 ma inną częstotliwość lub nieprawidłowy stan.");
    }

    public void RestoreState(AdLibOpl2State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state, _clockHz);
        state.Registers.CopyTo(_registers, 0);
        state.Phases.CopyTo(_phase, 0);
        for (var i = 0; i < _state.Length; i++)
        {
            _attenuation[i] = state.KeyStates is null ? Math.Min(0x3FF, state.Attenuation[i] * 2) : state.Attenuation[i];
            _state[i] = state.KeyStates is null && state.EnvelopeStates[i] == 0 ? EgState.Release : (EgState)state.EnvelopeStates[i];
        }
        state.EnvelopeAccumulators.CopyTo(_egAccumulator, 0);
        state.Keyed.CopyTo(_keyed, 0);
        (state.KeyStates ?? state.Keyed).CopyTo(_keyState, 0);
        _envelopeCounter = state.EnvelopeCounter;
        _needsPrepare = state.NeedsPrepare;
        _prepareCount = state.PrepareCount;
        _csmPending = state.CsmPending;
        _nativeClocks = state.KeyStates is null ? unchecked((uint)state.ChipTime) : state.NativeClocks;
        RefreshOperatorCache();
        state.Output.CopyTo(_output, 0);
        state.Levels.CopyTo(_levels, 0);
        state.Feedback1.CopyTo(_feedback1, 0);
        state.Feedback2.CopyTo(_feedback2, 0);
        _address = state.Address;
        _timer1Ticks = state.KeyStates is null ? (long)state.Timer1Remaining * 3_579_545 : state.Timer1Ticks;
        _timer2Ticks = state.KeyStates is null ? (long)state.Timer2Remaining * 3_579_545 : state.Timer2Ticks;
        _timer1Flag = state.Timer1Flag;
        _timer2Flag = state.Timer2Flag;
        _vibratoCounter = state.VibratoCounter;
        _tremoloCounter = state.TremoloCounter;
        _noise = state.Noise;
        _lastSample = state.LastSample;
        _chipRemainder = state.KeyStates is null ? state.ChipRemainder * 72 : state.ChipRemainder;
        _outputTime = state.OutputTime;
        _chipTime = state.ChipTime;
        _previousChipSample = state.PreviousChipSample;
        Enabled = state.Enabled;
        _pcm.Clear();
    }

    public virtual byte In(ushort port) => port == 0x388 ? Status : (byte)0xFF;

    public byte Status
    {
        get
        {
            var flags = ((_timer1Flag ? 0x40 : 0) | (_timer2Flag ? 0x20 : 0)) & ~_registers[4];
            return (byte)(0x06 | flags | (flags != 0 ? 0x80 : 0));
        }
    }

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
            _needsPrepare = true;
            return;
        }
        var old = _registers[address];
        _registers[address] = value;
        _needsPrepare = true;
        switch (address)
        {
            case 0x04:
                if ((value & 0x40) != 0) _timer1Flag = false;
                if ((value & 0x20) != 0) _timer2Flag = false;
                if ((value & 1) == 0) _timer1Ticks = 0;
                else if ((old & 1) == 0) _timer1Ticks = TimerPeriod(0);
                if ((value & 2) == 0) _timer2Ticks = 0;
                else if ((old & 2) == 0) _timer2Ticks = TimerPeriod(1) - ((_nativeClocks & 15) * 72L * _clockHz);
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
            SetKey(ModulatorOfChannel[channel], on);
            SetKey(ModulatorOfChannel[channel] + 3, on);
        }
        if (!rhythm) return;
        var drums = _registers[0xBD];
        var bass = (drums & 0x10) != 0;
        SetKey(12, _keyed[12] || bass); SetKey(15, _keyed[15] || bass);
        SetKey(13, _keyed[13] || (drums & 0x01) != 0);
        SetKey(16, _keyed[16] || (drums & 0x08) != 0);
        SetKey(14, _keyed[14] || (drums & 0x04) != 0);
        SetKey(17, _keyed[17] || (drums & 0x02) != 0);
    }

    private void SetKey(int op, bool on) => _keyed[op] = on;

    public virtual void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;
        if ((_registers[8] & 0x80) != 0 && _timer1Ticks != 0)
        {
            // CSM key pulses must be applied before the corresponding native sample.
            while (cycles > 0)
            {
                var untilSample = (_clockHz * 72 - _chipRemainder + 3_579_544) / 3_579_545;
                var step = Math.Min(cycles, Math.Max(1, untilSample));
                AdvanceSlice(step);
                cycles -= step;
            }
            return;
        }
        AdvanceSlice(cycles);
    }

    private void AdvanceSlice(long cycles)
    {
        var timerElapsed = checked(cycles * 3_579_545);
        if (AdvanceTimer(ref _timer1Ticks, TimerPeriod(0), ref _timer1Flag, timerElapsed) && (_registers[8] & 0x80) != 0)
        {
            _csmPending = true;
            _needsPrepare = true;
        }
        AdvanceTimer(ref _timer2Ticks, TimerPeriod(1), ref _timer2Flag, timerElapsed);
        // próbki układu przypadające na ten odcinek czasu (dokładnie, bez dryfu)
        var scaled = timerElapsed + _chipRemainder;
        var chipSamples = scaled / (_clockHz * 72);
        _chipRemainder = scaled % (_clockHz * 72);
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

    private long TimerPeriod(int timer) => (256L - _registers[2 + timer]) * (timer == 0 ? 288 : 1152) * _clockHz;
    private static int CpuCycles(long ticks) => (int)Math.Min(int.MaxValue, (ticks + 3_579_544) / 3_579_545);

    private static bool AdvanceTimer(ref long remaining, long period, ref bool flag, long elapsed)
    {
        if (remaining == 0) return false;
        remaining -= elapsed;
        if (remaining > 0) return false;
        flag = true;
        remaining = period - (-remaining % period);
        return true;
    }

    private int Fnum(int channel) => _registers[0xA0 + channel] | ((_registers[0xB0 + channel] & 3) << 8);
    private int Block(int channel) => (_registers[0xB0 + channel] >> 2) & 7;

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
        Array.Clear(_registers); Array.Clear(_phase); Array.Fill(_attenuation, 0x3FF); Array.Fill(_state, EgState.Release); Array.Clear(_egAccumulator);
        Array.Clear(_keyed); Array.Clear(_output); Array.Clear(_feedback1); Array.Clear(_feedback2);
        Array.Clear(_keyState); _envelopeCounter = _nativeClocks = 0; _needsPrepare = true; _prepareCount = 0; _csmPending = false;
        _address = 0; _timer1Ticks = _timer2Ticks = 0;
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
        private int _writeDiagnosticsEnabled;
        private long _scalarWriteCalls, _samples;
        private readonly Lock _gate = new();

        private int CountUnsafe => (int)Math.Min(_written - _read, _buffer.Length);

        public void Write(short sample)
        {
            lock (_gate)
            {
                if (Volatile.Read(ref _writeDiagnosticsEnabled) != 0) { _scalarWriteCalls++; _samples++; }
                _buffer[(int)(_written % _buffer.Length)] = sample;
                _written++;
                if (_written - _read > _buffer.Length) { _read = _written - _buffer.Length; _dropped++; }
            }
        }

        public void SetWriteDiagnosticsEnabled(bool enabled, bool reset)
        {
            lock (_gate)
            {
                if (reset) _scalarWriteCalls = _samples = 0;
                Volatile.Write(ref _writeDiagnosticsEnabled, enabled ? 1 : 0);
            }
        }

        public PcmWriteDiagnostics GetWriteDiagnostics()
        {
            lock (_gate) return new(_scalarWriteCalls, 0, _samples, new long[8]);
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
