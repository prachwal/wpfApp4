namespace WpfApp4.Emu.Devices.Audio;

/// <summary>Bufor PCM 16-bit mono dla jednego producenta i jednego konsumenta. Przepełnienie gubi najstarsze próbki.</summary>
public sealed class PcmRing(int sampleRate = 44_100, int capacity = 16_384)
{
    private readonly short[] _buffer = new short[ValidateCapacity(capacity)];
    private long _written;
    private long _read;
    private long _dropped;   // próbki nadpisane, zanim odczytał je odbiorca (producent szybszy od karty dźwiękowej: trzaski, przeskoki)
    private long _missing;   // próbki, których odbiorca nie zastał (producent wolniejszy: cisza lub powtórzona próbka)
    // Producent (Write) przesuwa _read przy przepełnieniu, a konsument (Read) też go zmienia, więc bez blokady aktualizacje się gubią.
    private readonly object _gate = new();

    public int SampleRate { get; } = sampleRate > 0 ? sampleRate : throw new ArgumentOutOfRangeException(nameof(sampleRate));
    public int Count { get { lock (_gate) return CountUnsafe; } }
    private int CountUnsafe => (int)Math.Min(_written - _read, _buffer.Length);

    public void Write(short sample)
    {
        lock (_gate) WriteUnsafe(sample);
    }

    public void Write(ReadOnlySpan<short> samples)
    {
        lock (_gate) foreach (var sample in samples) WriteUnsafe(sample);
    }

    private void WriteUnsafe(short sample)
    {
        _buffer[(int)(_written % _buffer.Length)] = sample;
        _written++;
        if (_written - _read > _buffer.Length) { _read = _written - _buffer.Length; _dropped++; }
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

    /// <summary>Liczniki od startu: nadpisane i niedostarczone próbki oraz aktualne zapełnienie.</summary>
    public (long Dropped, long Missing, int Buffered) Stats { get { lock (_gate) return (_dropped, _missing, CountUnsafe); } }

    public short[] CopyRecent(int count)
    {
        lock (_gate)
        {
            var length = Math.Clamp(count, 0, CountUnsafe);
            var result = new short[length];
            var start = _written - length;
            for (var i = 0; i < length; i++) result[i] = _buffer[(int)((start + i) % _buffer.Length)];
            return result;
        }
    }

    private static int ValidateCapacity(int value) => value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
}
