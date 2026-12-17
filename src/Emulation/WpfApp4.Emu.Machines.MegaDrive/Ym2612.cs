using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.MegaDrive;

public sealed record Ym2612Snapshot(byte[][] Registers, byte[] AddressLatch, double[] Phase, float[] Envelope,
    byte[] EnvelopeStage, bool[] KeyOn, int TimerA, int TimerB, int TimerACounter, int TimerBCounter,
    byte TimerMode, byte Status, byte Dac, bool DacEnabled, int BusyCycles, long ClockRemainder,
    long SamplePhase, short[] Samples, int SampleRead, int SampleWrite, float LastDac);

/// <summary>Two-bank six-channel FM/ DAC device with per-operator ADSR envelope progression.</summary>
public sealed class Ym2612 : IAudioStreamAvailability
{
    private const int RingSize = 16384;
    private const int OperatorsPerChannel = 4;
    private static readonly float[] TotalLevel = CreateTotalLevelTable();
    private static readonly float[] SustainLevels = CreateSustainLevelTable();
    private static readonly float[] DecayFactor = CreateDecayFactorTable();
    private static readonly float[] AttackStep = CreateAttackStepTable();
    private static readonly float[] FeedbackScale = CreateFeedbackScaleTable();
    private readonly byte[][] _registers = [new byte[256], new byte[256]];
    private readonly byte[] _addressLatch = new byte[2];
    private readonly double[] _phase = new double[24];
    private readonly float[] _envelope = new float[24];
    private readonly byte[] _envelopeStage = new byte[24];
    private readonly bool[] _keyOn = new bool[24];
    private readonly short[] _samples = new short[RingSize];
    private int _timerA, _timerB, _timerACounter, _timerBCounter, _busyCycles;
    private byte _timerMode, _status, _dac;
    private bool _dacEnabled;
    private long _clockRemainder, _samplePhase;
    private int _sampleRead, _sampleWrite;
    private float _lastDac;
    private int _chipClockHz = 7_670_454;
    // Poprzednie wyjścia operatora 1 do sprzężenia zwrotnego; nie wchodzą do migawki (po Restore sprzężenie zaczyna od ciszy).
    private readonly float[] _feedback1 = new float[6], _feedback2 = new float[6];

    public const int OutputSampleRate = 44_100;
    public int SampleRate => OutputSampleRate;
    public bool HasAudioStream => true;
    public byte Status => (byte)(_status | (_busyCycles > 0 ? 0x80 : 0));

    public byte ReadStatus(int bank = 0) => Status;
    public void WriteAddress(int bank, byte address) => _addressLatch[bank & 1] = address;
    public void WriteData(int bank, byte value)
    {
        bank &= 1;
        byte address = _addressLatch[bank];
        _registers[bank][address] = value;
        _busyCycles = 32;
        if (bank == 0)
        {
            if (address == 0x24) _timerA = (_timerA & 3) | (value << 2);
            else if (address == 0x25) _timerA = (_timerA & 0x3FC) | (value & 3);
            else if (address == 0x26) _timerB = value;
            else if (address == 0x27) { _timerMode = value; if ((value & 0x10) != 0) _status &= 0xFE; if ((value & 0x20) != 0) _status &= 0xFD; }
            else if (address == 0x2A) _dac = value;
            else if (address == 0x2B) _dacEnabled = (value & 0x80) != 0;
            else if (address == 0x28) SetKeys(value);
        }
    }

    public Ym2612Snapshot Capture() => new(_registers.Select(static x => (byte[])x.Clone()).ToArray(), (byte[])_addressLatch.Clone(),
        (double[])_phase.Clone(), (float[])_envelope.Clone(), (byte[])_envelopeStage.Clone(), (bool[])_keyOn.Clone(),
        _timerA, _timerB, _timerACounter, _timerBCounter, _timerMode, _status, _dac, _dacEnabled, _busyCycles,
        _clockRemainder, _samplePhase, (short[])_samples.Clone(), _sampleRead, _sampleWrite, _lastDac);

    public void Restore(Ym2612Snapshot s)
    {
        if (s.Registers.Length != 2 || s.Registers[0].Length != 256 || s.Registers[1].Length != 256 || s.Samples.Length != RingSize) throw new ArgumentException("Invalid YM2612 snapshot.", nameof(s));
        for (int i = 0; i < 2; i++) s.Registers[i].CopyTo(_registers[i], 0);
        s.AddressLatch.CopyTo(_addressLatch, 0); s.Phase.CopyTo(_phase, 0); s.Envelope.CopyTo(_envelope, 0); s.EnvelopeStage.CopyTo(_envelopeStage, 0); s.KeyOn.CopyTo(_keyOn, 0);
        _timerA=s.TimerA; _timerB=s.TimerB; _timerACounter=s.TimerACounter; _timerBCounter=s.TimerBCounter; _timerMode=s.TimerMode; _status=s.Status;
        _dac=s.Dac; _dacEnabled=s.DacEnabled; _busyCycles=s.BusyCycles; _clockRemainder=s.ClockRemainder; _samplePhase=s.SamplePhase;
        s.Samples.CopyTo(_samples, 0); _sampleRead=s.SampleRead; _sampleWrite=s.SampleWrite; _lastDac=s.LastDac;
    }

    public void Reset()
    {
        foreach (byte[] bank in _registers) Array.Clear(bank);
        Array.Clear(_feedback1); Array.Clear(_feedback2);
        Array.Clear(_addressLatch); Array.Clear(_phase); Array.Clear(_envelope); Array.Clear(_envelopeStage); Array.Clear(_keyOn); Array.Clear(_samples);
        _timerA=_timerB=_timerACounter=_timerBCounter=_busyCycles=0; _timerMode=_status=_dac=0; _dacEnabled=false;
        _clockRemainder=_samplePhase=0; _sampleRead=_sampleWrite=0; _lastDac=0;
    }

    public void Advance(long chipCycles, int chipClockHz)
    {
        if (chipCycles <= 0) return;
        _chipClockHz = chipClockHz;
        _busyCycles = Math.Max(0, _busyCycles - (int)Math.Min(int.MaxValue, chipCycles));
        if ((_timerMode & 1) != 0) TickTimerA(chipCycles);
        if ((_timerMode & 2) != 0) TickTimerB(chipCycles);
        _samplePhase += chipCycles * (long)OutputSampleRate;
        while (_samplePhase >= chipClockHz)
        {
            _samplePhase -= chipClockHz;
            Enqueue(RenderSample());
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        int count = 0;
        while (count < destination.Length && _sampleRead != _sampleWrite)
        { destination[count++] = _samples[_sampleRead]; _sampleRead = (_sampleRead + 1) & (RingSize - 1); }
        return count;
    }

    private void SetKeys(byte value)
    {
        int channelBits = value & 3;
        if (channelBits == 3) return;
        int bank = (value >> 2) & 1;
        int channel = channelBits + bank * 3;
        for (int op = 0; op < OperatorsPerChannel; op++)
        {
            int index = channel * OperatorsPerChannel + op;
            bool on = (value & (0x10 << op)) != 0;
            if (on && !_keyOn[index])
            {
                _phase[index] = 0;
                _envelopeStage[index] = 1;
            }
            else if (!on && _keyOn[index])
            {
                if (_envelope[index] <= 0f)
                {
                    _envelope[index] = 0f;
                    _envelopeStage[index] = 0;
                }
                else
                {
                    _envelopeStage[index] = 4;
                }
            }
            _keyOn[index] = on;
        }
    }

    private void TickTimerA(long cycles)
    {
        // Timer A: (1024 - NA) kroków co 144 takty układu (18,77 µs przy 7,67 MHz); flaga to bit 0 statusu.
        int period = Math.Max(1, (1024 - _timerA) * 144);
        _timerACounter += (int)Math.Min(int.MaxValue, cycles);
        if (_timerACounter >= period) { _timerACounter %= period; if ((_timerMode & 4) != 0) _status |= 1; }
    }
    private void TickTimerB(long cycles)
    {
        // Timer B: (256 - NB) kroków co 16 × 144 taktów (300,3 µs przy 7,67 MHz); flaga to bit 1 statusu.
        int period = Math.Max(1, (256 - _timerB) * 2304);
        _timerBCounter += (int)Math.Min(int.MaxValue, cycles);
        if (_timerBCounter >= period) { _timerBCounter %= period; if ((_timerMode & 8) != 0) _status |= 2; }
    }

    private short RenderSample()
    {
        float mix = 0;
        Span<float> output = stackalloc float[4];
        for (int channel = 0; channel < 6; channel++)
        {
            if (_dacEnabled && channel == 5) continue;
            int bank = channel / 3, localChannel = channel % 3;
            int fnum = _registers[bank][0xA0 + localChannel] | ((_registers[bank][0xA4 + localChannel] & 7) << 8);
            int block = (_registers[bank][0xA4 + localChannel] >> 3) & 7;
            int kc = KeyCode(fnum, block);
            // f = fnum × 2^blok × fM / (144 × 2^21); przyrost fazy to f / częstotliwość próbkowania wyjścia.
            double channelFrequency = Math.Max(1, fnum) * (double)(1 << block) * _chipClockHz / (144.0 * 2097152.0 * OutputSampleRate);
            int algorithm = _registers[bank][0xB0 + localChannel] & 7;
            int feedbackLevel = (_registers[bank][0xB0 + localChannel] >> 3) & 7;
            output.Clear();
            for (int op = 0; op < 4; op++)
            {
                int index = channel * 4 + op;
                int regSlot = SlotRegister(op);
                byte multiple = _registers[bank][0x30 + localChannel + regSlot * 4];
                double multipleValue = multiple & 15;
                _phase[index] += channelFrequency * (multipleValue == 0 ? 0.5 : multipleValue);
                if (_phase[index] >= 1) _phase[index] -= Math.Floor(_phase[index]);
                AdvanceEnvelope(index,
                    _registers[bank][0x50 + localChannel + regSlot * 4],
                    _registers[bank][0x60 + localChannel + regSlot * 4],
                    _registers[bank][0x70 + localChannel + regSlot * 4],
                    _registers[bank][0x80 + localChannel + regSlot * 4],
                    kc);
                int tl = _registers[bank][0x40 + localChannel + regSlot * 4] & 0x7F;
                // Wyjście ±1 odpowiada modulacji fazy ±2 obrotów; sprzężenie operatora 1 to (poprzednie + przedostatnie) × 2^(FB − 8) obrotu.
                double mod = op == 0 ? (_feedback1[channel] + _feedback2[channel]) * FeedbackScale[feedbackLevel] : Modulation(algorithm, op, output) * 2.0;
                output[op] = (float)(Math.Sin((_phase[index] + mod) * Math.Tau) * _envelope[index] * TotalLevel[tl]);
            }
            _feedback2[channel] = _feedback1[channel];
            _feedback1[channel] = output[0];
            float channelOut = algorithm switch
            {
                < 4 => output[3], 4 => output[1] + output[3], < 7 => output[1] + output[2] + output[3],
                _ => output[0] + output[1] + output[2] + output[3]
            };
            byte pan = _registers[bank][0xB4 + localChannel];
            if ((pan & 0xC0) != 0) mix += channelOut * 0.5f; // bity 7 (L) i 6 (R); wyjście jest mono, więc słychać kanał włączony na dowolną stronę
        }
        _lastDac = _dacEnabled ? (_dac - 128) / 128f : 0;
        mix += _lastDac;
        return (short)Math.Clamp((int)(mix * 8192), short.MinValue, short.MaxValue);
    }

    private void AdvanceEnvelope(int index, byte reg50, byte reg60, byte reg70, byte reg80, int kc)
    {
        int rks = kc >> (3 - ((reg50 >> 6) & 3));
        switch (_envelopeStage[index])
        {
            case 1:
                int ar = reg50 & 31;
                if (ar == 0) break;
                int attackRate = Math.Min(63, ar * 2 + rks);
                if (attackRate >= 62) { _envelope[index] = 1f; _envelopeStage[index] = 2; }
                else
                {
                    _envelope[index] = Math.Min(1f, _envelope[index] + AttackStep[attackRate]);
                    if (_envelope[index] >= 1f) _envelopeStage[index] = 2;
                }
                break;
            case 2:
                float slTarget = SustainLevels[(reg80 >> 4) & 15];
                if (_envelope[index] <= slTarget) { _envelope[index] = slTarget; _envelopeStage[index] = 3; break; }
                int d1r = reg60 & 31;
                if (d1r == 0) break;
                int decayRate = Math.Min(63, d1r * 2 + rks);
                _envelope[index] *= DecayFactor[decayRate];
                if (_envelope[index] <= slTarget) { _envelope[index] = slTarget; _envelopeStage[index] = 3; }
                break;
            case 3:
                int d2r = reg70 & 31;
                if (d2r == 0) break;
                int sustainRate = Math.Min(63, d2r * 2 + rks);
                _envelope[index] *= DecayFactor[sustainRate];
                if (_envelope[index] <= 1e-5f) _envelope[index] = 0f;
                break;
            case 4:
                int rr = reg80 & 15;
                int releaseRate = Math.Min(63, ((rr << 1) | 1) * 2 + rks);
                _envelope[index] *= DecayFactor[releaseRate];
                if (_envelope[index] <= 1e-4f) { _envelope[index] = 0f; _envelopeStage[index] = 0; }
                break;
        }
    }

    private static int KeyCode(int fnum, int block)
    {
        int f4 = (fnum >> 10) & 1;
        int f3 = (fnum >> 9) & 1;
        int f2 = (fnum >> 8) & 1;
        int f1 = (fnum >> 7) & 1;
        int bit0 = (f4 & (f3 | f2 | f1)) | ((f4 ^ 1) & f3 & f2 & f1);
        return (block << 2) | (f4 << 1) | bit0;
    }

    /// <summary>Wejście modulujące operatora 2–4 (indeksy 1–3) w algorytmach 0–7 (układ połączeń z dokumentacji YM2612).</summary>
    private static float Modulation(int algorithm, int op, ReadOnlySpan<float> o) => op switch
    {
        1 => algorithm is 0 or 3 or 4 or 5 or 6 ? o[0] : 0,
        2 => algorithm switch { 0 => o[1], 1 => o[0] + o[1], 2 => o[1], 5 => o[0], _ => 0 },
        _ => algorithm switch { 0 or 1 or 4 => o[2], 2 => o[0] + o[2], 3 => o[1] + o[2], 5 => o[0], _ => 0 },
    };

    private static int SlotRegister(int operatorIndex) => operatorIndex switch { 0 => 0, 1 => 2, 2 => 1, _ => 3 };
    private static float[] CreateTotalLevelTable()
    {
        var table = new float[128];
        for (int i = 0; i < table.Length; i++) table[i] = (float)Math.Pow(10, -0.75 * i / 20.0); // TL: 0,75 dB na krok, 127 ≈ −95 dB
        return table;
    }
    private static float[] CreateSustainLevelTable()
    {
        var table = new float[16];
        for (int i = 0; i < 15; i++) table[i] = (float)Math.Pow(10.0, -3.0 * i / 20.0); // SL: 3 dB na krok
        table[15] = 0f; // SL = 15 oznacza −93 dB (ciszę)
        return table;
    }
    private static double StepsPerSample(int rate)
    {
        double stepsPerEgClock = rate < 2 ? 0.0 : rate < 4 ? (rate - 1) / 2048.0 : Math.Min(8.0, (4 + (rate & 3)) * Math.Pow(2.0, (rate >> 2) - 13));
        return stepsPerEgClock * (7_670_454.0 / (432.0 * OutputSampleRate));
    }
    private static float[] CreateDecayFactorTable()
    {
        var table = new float[64];
        for (int r = 0; r < table.Length; r++)
        {
            double steps = StepsPerSample(r);
            table[r] = steps <= 0.0 ? 1.0f : (float)Math.Pow(10.0, -0.09375 * steps / 20.0);
        }
        return table;
    }
    private static float[] CreateAttackStepTable()
    {
        var table = new float[64];
        for (int r = 0; r < table.Length; r++)
            table[r] = r >= 62 ? 1.0f : (float)(StepsPerSample(r) / 512.0);
        return table;
    }
    private static float[] CreateFeedbackScaleTable()
    {
        var table = new float[8];
        for (int fb = 1; fb < table.Length; fb++) table[fb] = (float)Math.Pow(2.0, fb - 8);
        return table;
    }
    private void Enqueue(short sample) { int next = (_sampleWrite + 1) & (RingSize - 1); if (next == _sampleRead) _sampleRead = (_sampleRead + 1) & (RingSize - 1); _samples[_sampleWrite] = sample; _sampleWrite = next; }
}
