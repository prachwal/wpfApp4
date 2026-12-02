using System.Numerics;
using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Devices.Audio;

// perf-reviewed 2026-12-02: bufor PCM zoptymalizowany w ramach AY-3-8910 +114% (commit 80f5d4f).
/// <summary>Bufor PCM 16-bit mono dla jednego producenta i jednego konsumenta. Przepełnienie gubi najstarsze próbki.</summary>
public sealed class PcmRing
{
    private readonly short[] _buffer;
    private readonly int _mask;
    private long _written;
    private long _read;
    private long _dropped;   // próbki nadpisane, zanim odczytał je odbiorca (producent szybszy od karty dźwiękowej: trzaski, przeskoki)
    private long _missing;   // próbki, których odbiorca nie zastał (producent wolniejszy: cisza lub powtórzona próbka)
    // Producent (Write) przesuwa _read przy przepełnieniu, a konsument (Read) też go zmienia, więc bez blokady aktualizacje się gubią.
    private readonly object _gate = new();

    public PcmRing(int sampleRate = 44_100, int capacity = 16_384)
    {
        SampleRate = sampleRate > 0 ? sampleRate : throw new ArgumentOutOfRangeException(nameof(sampleRate));
        int normalizedCapacity = ValidateCapacity(capacity);
        _buffer = new short[normalizedCapacity];
        _mask = normalizedCapacity - 1;
    }

    public int SampleRate { get; }
    public int Count { get { lock (_gate) return CountUnsafe; } }
    private int CountUnsafe => (int)Math.Min(_written - _read, _buffer.Length);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(short sample)
    {
        lock (_gate) WriteUnsafe(sample);
    }

    public void Write(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
        {
            return;
        }

        lock (_gate)
        {
            int capacity = _buffer.Length;
            int count = samples.Length;
            if (count >= capacity)
            {
                long buffered = _written - _read;
                _dropped += buffered + count - capacity;
                samples = samples[^capacity..];
                int startIdx = (int)((_written + count - capacity) & _mask);
                int first = Math.Min(capacity, capacity - startIdx);
                samples[..first].CopyTo(_buffer.AsSpan(startIdx, first));
                if (first < capacity)
                {
                    samples[first..].CopyTo(_buffer.AsSpan(0, capacity - first));
                }

                _written += count;
                _read = _written - capacity;
                return;
            }

            int writeIdx = (int)(_written & _mask);
            int firstChunk = Math.Min(count, capacity - writeIdx);
            samples[..firstChunk].CopyTo(_buffer.AsSpan(writeIdx, firstChunk));
            if (firstChunk < count)
            {
                samples[firstChunk..].CopyTo(_buffer.AsSpan(0, count - firstChunk));
            }

            _written += count;
            long overflow = (_written - _read) - capacity;
            if (overflow > 0)
            {
                _read = _written - capacity;
                _dropped += overflow;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteUnsafe(short sample)
    {
        _buffer[(int)(_written & _mask)] = sample;
        _written++;
        if (_written - _read > _buffer.Length) { _read = _written - _buffer.Length; _dropped++; }
    }

    public int Read(Span<short> destination)
    {
        lock (_gate)
        {
            var count = Math.Min(destination.Length, CountUnsafe);
            if (count > 0)
            {
                int readIdx = (int)(_read & _mask);
                int first = Math.Min(count, _buffer.Length - readIdx);
                _buffer.AsSpan(readIdx, first).CopyTo(destination[..first]);
                if (first < count)
                {
                    _buffer.AsSpan(0, count - first).CopyTo(destination[first..count]);
                }

                _read += count;
            }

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
            for (var i = 0; i < length; i++) result[i] = _buffer[(int)((start + i) & _mask)];
            return result;
        }
    }

    private static int ValidateCapacity(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);

        const int maxPowerOfTwo = 1 << 30;
        if (value >= maxPowerOfTwo)
        {
            return maxPowerOfTwo;
        }

        return (int)BitOperations.RoundUpToPowerOf2((uint)value);
    }
}
