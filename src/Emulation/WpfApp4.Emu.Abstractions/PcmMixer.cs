namespace WpfApp4.Emu.Abstractions;

/// <summary>Miksuje strumienie o wspólnej osi czasu i ponownie napełnia bufory po niedoborze.</summary>
public sealed class PcmMixer : IAudioStreamSource
{
    private readonly IBufferedAudioStreamSource[] _sources;
    private readonly int[] _debt;
    private readonly short[] _last;
    private readonly object _gate = new();
    private readonly int _prefill;
    private short[] _scratch = [];
    private int[] _sum = [];
    private bool _primed;

    public PcmMixer(int prefillSamples, params IBufferedAudioStreamSource?[] sources)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(prefillSamples);
        _sources = sources.OfType<IBufferedAudioStreamSource>().ToArray();
        _debt = new int[_sources.Length];
        _last = new short[_sources.Length];
        if (_sources.Length == 0) throw new ArgumentException("Wymagane jest źródło PCM.", nameof(sources));
        SampleRate = _sources[0].SampleRate;
        if (_sources.Any(source => source.SampleRate != SampleRate))
            throw new ArgumentException("Źródła PCM muszą mieć tę samą częstotliwość.", nameof(sources));
        _prefill = prefillSamples;
    }

    public int SampleRate { get; }
    public long Underruns { get; private set; }

    public int ReadSamples(Span<short> destination)
    {
        lock (_gate) return ReadLocked(destination);
    }

    private int ReadLocked(Span<short> destination)
    {
        if (destination.IsEmpty) return 0;
        int available = int.MaxValue;
        for (int i = 0; i < _sources.Length; i++)
            available = Math.Min(available, _sources[i].AvailableSamples - _debt[i]);
        // Zegary układów zaokrąglają granicę próbki w różnych miejscach. Jedną próbkę można przytrzymać i później pominąć.
        int required = Math.Max(1, destination.Length - 1);
        int length = destination.Length;
        if (_primed && available < required)
        {
            _primed = false;
            Underruns++;
            length = Math.Max(0, available);
        }
        if (!_primed && available >= Math.Max(_prefill - 1, required)) _primed = true;
        if ((!_primed && length == destination.Length) || length == 0) { destination.Clear(); return 0; }
        destination[length..].Clear();
        destination = destination[..length];

        if (_scratch.Length < destination.Length) { _scratch = new short[destination.Length]; _sum = new int[destination.Length]; }
        var scratch = _scratch.AsSpan(0, destination.Length);
        var sum = _sum.AsSpan(0, destination.Length);
        sum.Clear();
        Span<short> discard = stackalloc short[1];
        for (int sourceIndex = 0; sourceIndex < _sources.Length; sourceIndex++)
        {
            var source = _sources[sourceIndex];
            if (_debt[sourceIndex] != 0)
            {
                source.ReadSamples(discard);
                _debt[sourceIndex] = 0;
            }
            int count = source.ReadSamples(scratch);
            if (count > 0) _last[sourceIndex] = scratch[count - 1];
            if (count < scratch.Length) { scratch[count..].Fill(_last[sourceIndex]); _debt[sourceIndex] = scratch.Length - count; }
            for (int i = 0; i < scratch.Length; i++) sum[i] += scratch[i];
        }
        for (int i = 0; i < destination.Length; i++) destination[i] = (short)Math.Clamp(sum[i], short.MinValue, short.MaxValue);
        return destination.Length;
    }

    /// <summary>Po resecie lub odtworzeniu źródła mają puste bufory i wymagają ponownego zapełnienia.</summary>
    public void Reset()
    {
        lock (_gate) { _primed = false; Underruns = 0; Array.Clear(_debt); Array.Clear(_last); }
    }
}
