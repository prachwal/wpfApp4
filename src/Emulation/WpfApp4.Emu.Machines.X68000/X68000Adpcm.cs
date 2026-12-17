namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000AdpcmState(bool Playing, byte Data, int Nibble, int Signal, int Step, long DecodePhase,
    long SamplePhase, short[] Samples, int Head, int Count);

/// <summary>MSM6258 four-bit playback and its byte request clock.</summary>
public sealed class X68000Adpcm
{
    private const int Capacity = 65_536;
    private static readonly int[] Shift = [-1, -1, -1, -1, 2, 4, 6, 8];
    private static readonly int[] Steps = CreateSteps();
    private readonly short[] _samples = new short[Capacity];
    private readonly int _cpuHz;
    private readonly X68000Storage _storage;
    private bool _playing;
    private byte _data;
    private int _nibble, _signal = -2, _step, _head, _count;
    private long _decodePhase, _samplePhase;
    private int _clock = 8_000_000, _divider = 1024, _pan;

    public X68000Adpcm(int cpuHz, X68000Storage storage) { _cpuHz = cpuHz; _storage = storage; }
    public bool Playing => _playing;
    public byte Status => _playing ? (byte)0 : (byte)0x80;
    public void Configure(byte portC, bool halfClock)
    {
        _clock = halfClock ? 4_000_000 : 8_000_000;
        _divider = ((portC >> 2) & 3) switch { 0 => 1024, 1 => 768, _ => 512 };
        _pan = portC & 3;
    }
    public void Control(byte value)
    {
        if ((value & 1) != 0 || (value & 2) == 0) { _playing = false; return; }
        if (!_playing) { _playing = true; _signal = -2; _step = _nibble = 0; _decodePhase = 0; }
    }
    public void WriteData(byte value) { _data = value; _nibble = 0; }

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        long samples = (_samplePhase + cycles * X68000Opm.SampleRate) / _cpuHz;
        _samplePhase = (_samplePhase + cycles * X68000Opm.SampleRate) % _cpuHz;
        if (!_playing)
        {
            if (samples >= Capacity) { Array.Clear(_samples); _head = 0; _count = Capacity; return; }
            for (long i = 0; i < samples; i++) Push(0);
            return;
        }
        for (long i = 0; i < samples; i++)
        {
            _decodePhase += _clock;
            long period = (long)X68000Opm.SampleRate * _divider;
            while (_decodePhase >= period)
            {
                _decodePhase -= period;
                if (_nibble == 0) _storage.RequestAdpcm();
                int nibble = (_data >> _nibble) & 15;
                Decode(nibble); _nibble ^= 4;
            }
            int sample = _pan == 3 ? 0 : _signal << 4;
            Push((short)sample);
        }
    }

    private void Decode(int nibble)
    {
        int step = Steps[_step];
        int delta = (step >> 3) + ((nibble & 4) != 0 ? step : 0) + ((nibble & 2) != 0 ? step >> 1 : 0) + ((nibble & 1) != 0 ? step >> 2 : 0);
        _signal = Math.Clamp(_signal + ((nibble & 8) != 0 ? -delta : delta), -512, 511);
        _step = Math.Clamp(_step + Shift[nibble & 7], 0, 48);
    }
    private void Push(short sample)
    {
        if (_count == Capacity) { _head = (_head + 1) & (Capacity - 1); _count--; }
        _samples[(_head + _count++) & (Capacity - 1)] = sample;
    }
    public int ReadSamples(Span<short> destination)
    {
        int count = Math.Min(destination.Length, _count);
        for (int i = 0; i < count; i++) destination[i] = _samples[(_head + i) & (Capacity - 1)];
        _head = (_head + count) & (Capacity - 1); _count -= count; return count;
    }
    public void Reset() { _playing = false; _data = 0; _nibble = _step = _head = _count = 0; _signal = -2; _decodePhase = _samplePhase = 0; }
    public X68000AdpcmState Capture() => new(_playing, _data, _nibble, _signal, _step, _decodePhase, _samplePhase, (short[])_samples.Clone(), _head, _count);
    public void Restore(X68000AdpcmState state)
    {
        if (state.Samples.Length != Capacity || (uint)state.Head >= Capacity || (uint)state.Count > Capacity ||
            state.Nibble is not (0 or 4) || state.Step is < 0 or > 48 || state.Signal is < -512 or > 511 ||
            state.SamplePhase < 0 || state.SamplePhase >= _cpuHz || state.DecodePhase < 0)
            throw new ArgumentException("Invalid MSM6258 state.", nameof(state));
        _playing = state.Playing; _data = state.Data; _nibble = state.Nibble; _signal = state.Signal; _step = state.Step;
        _decodePhase = state.DecodePhase; _samplePhase = state.SamplePhase; _head = state.Head; _count = state.Count;
        state.Samples.CopyTo(_samples, 0);
    }
    private static int[] CreateSteps()
    {
        int[] steps = new int[49];
        for (int i = 0; i < steps.Length; i++) steps[i] = (int)Math.Floor(16 * Math.Pow(1.1, i));
        return steps;
    }
}
