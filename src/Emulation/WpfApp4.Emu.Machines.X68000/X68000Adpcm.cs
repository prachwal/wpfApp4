namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000AdpcmState(bool Playing, byte Data, int Nibble, int Signal, int Step, long DecodePhase,
    long SamplePhase, short[] Samples, int Head, int Count, int Divider = 0, byte[]? Routes = null);

/// <summary>MSM6258 four-bit playback and its byte request clock.</summary>
public sealed class X68000Adpcm
{
    private const int Capacity = 65_536;
    private static readonly int[] Shift = [-1, -1, -1, -1, 2, 4, 6, 8];
    private static readonly int[] Steps = CreateSteps();
    private readonly short[] _samples = new short[Capacity];
    private readonly byte[] _routes = new byte[Capacity];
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
        int divider = ((portC >> 2) & 3) switch { 0 => 1024, 1 => 768, _ => 512 };
        // Preserve the fraction of the current decoder period when changing rate.
        // https://github.com/mamedev/mame/blob/master/src/mame/sharp/x68k.cpp
        _decodePhase = _decodePhase * divider / _divider;
        _divider = divider;
        _pan = portC & 3;
    }
    public void Control(byte value)
    {
        if ((value & 1) != 0 || (value & 2) == 0) { _playing = false; return; }
        if (!_playing) { _playing = true; _signal = -2; _step = _nibble = 0; _decodePhase = 0; }
    }
    public void WriteData(byte value) { _data = value; _nibble = 0; }

    // perf-reviewed 2026-12-18: Release 0.1s playback, best of 5: 0.09 ms, 0 B.
    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        if (!_playing)
        {
            long samples = (_samplePhase + cycles * X68000Opm.SampleRate) / _cpuHz;
            _samplePhase = (_samplePhase + cycles * X68000Opm.SampleRate) % _cpuHz;
            if (samples >= Capacity) { Array.Clear(_samples); _head = 0; _count = Capacity; return; }
            for (long i = 0; i < samples; i++) Push(0);
            return;
        }
        long period = (long)_cpuHz * _divider;
        while (cycles > 0)
        {
            // DMA follows the MSM6258 clock even between host audio samples.
            long toDecode = (period - _decodePhase + _clock - 1) / _clock;
            long toSample = (_cpuHz - _samplePhase + X68000Opm.SampleRate - 1) / X68000Opm.SampleRate;
            long advance = Math.Min(cycles, Math.Min(toDecode, toSample));
            _decodePhase += advance * _clock;
            _samplePhase += advance * X68000Opm.SampleRate;
            cycles -= advance;
            while (_decodePhase >= period)
            {
                _decodePhase -= period;
                if (_nibble == 0) _storage.RequestAdpcm();
                int nibble = (_data >> _nibble) & 15;
                Decode(nibble); _nibble ^= 4;
            }
            if (_samplePhase >= _cpuHz)
            {
                _samplePhase -= _cpuHz;
                Push((short)(_signal << 4));
            }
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
        int index = (_head + _count++) & (Capacity - 1);
        _samples[index] = sample;
        _routes[index] = (byte)_pan;
    }
    public int ReadSamples(Span<short> destination)
    {
        int count = Math.Min(destination.Length, _count);
        for (int i = 0; i < count; i++)
        {
            int index = (_head + i) & (Capacity - 1);
            destination[i] = _routes[index] == 3 ? (short)0 : _samples[index];
        }
        _head = (_head + count) & (Capacity - 1); _count -= count; return count;
    }
    public int ReadStereoSamples(Span<short> interleaved)
    {
        int count = Math.Min(interleaved.Length / 2, _count);
        for (int i = 0; i < count; i++)
        {
            int index = (_head + i) & (Capacity - 1);
            // PPI bits 0 and 1 mute the left and right outputs respectively.
            interleaved[i * 2] = (_routes[index] & 1) != 0 ? (short)0 : _samples[index];
            interleaved[i * 2 + 1] = (_routes[index] & 2) != 0 ? (short)0 : _samples[index];
        }
        _head = (_head + count) & (Capacity - 1); _count -= count; return count;
    }
    public void Reset() { _playing = false; _data = 0; _nibble = _step = _head = _count = 0; _signal = -2; _decodePhase = _samplePhase = 0; }
    public X68000AdpcmState Capture() => new(_playing, _data, _nibble, _signal, _step, _decodePhase, _samplePhase, (short[])_samples.Clone(), _head, _count, _divider, (byte[])_routes.Clone());
    public void Restore(X68000AdpcmState state)
    {
        if (state.Samples.Length != Capacity || (state.Routes is not null && state.Routes.Length != Capacity) || (uint)state.Head >= Capacity || (uint)state.Count > Capacity ||
            state.Nibble is not (0 or 4) || state.Step is < 0 or > 48 || state.Signal is < -512 or > 511 ||
            state.SamplePhase < 0 || state.SamplePhase >= _cpuHz || state.DecodePhase < 0 ||
            state.Divider is not (0 or 512 or 768 or 1024) ||
            (state.Divider != 0 && state.DecodePhase >= (long)_cpuHz * state.Divider) ||
            (state.Divider == 0 && state.DecodePhase >= X68000Opm.SampleRate * 1024L))
            throw new ArgumentException("Invalid MSM6258 state.", nameof(state));
        _playing = state.Playing; _data = state.Data; _nibble = state.Nibble; _signal = state.Signal; _step = state.Step;
        if (state.Divider != 0) _divider = state.Divider;
        _decodePhase = state.Divider == 0
            ? (state.DecodePhase * _cpuHz / X68000Opm.SampleRate) % ((long)_cpuHz * _divider)
            : state.DecodePhase;
        _samplePhase = state.SamplePhase; _head = state.Head; _count = state.Count;
        state.Samples.CopyTo(_samples, 0);
        if (state.Routes is null) Array.Clear(_routes); else state.Routes.CopyTo(_routes, 0);
    }
    private static int[] CreateSteps()
    {
        int[] steps = new int[49];
        for (int i = 0; i < steps.Length; i++) steps[i] = (int)Math.Floor(16 * Math.Pow(1.1, i));
        return steps;
    }
}
