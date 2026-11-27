namespace WpfApp4.Emu.Music.Contracts;

/// <summary>
/// Akumulator próbek dla wykresów przebiegu (oscyloskop / histogram falowy): osobny bufor pierścieniowy na każdy pas
/// (miks oraz poszczególne głosy układu dźwiękowego). Bezpieczny wątkowo między wątkiem audio a wątkiem UI.
/// </summary>
public sealed class ScopeBuffer
{
    private readonly float[][] _rings;
    private readonly long[] _written;
    private readonly object _gate = new();

    public ScopeBuffer(IReadOnlyList<string> laneNames, double sampleRate, int capacity = 1 << 16)
    {
        ArgumentNullException.ThrowIfNull(laneNames);
        ArgumentOutOfRangeException.ThrowIfZero(laneNames.Count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 64);

        LaneNames = [.. laneNames];
        SampleRate = sampleRate;
        Capacity = capacity;
        _rings = new float[LaneNames.Count][];
        for (int lane = 0; lane < _rings.Length; lane++)
        {
            _rings[lane] = new float[capacity];
        }

        _written = new long[LaneNames.Count];
    }

    public IReadOnlyList<string> LaneNames { get; }

    public int LaneCount => LaneNames.Count;

    /// <summary>Częstotliwość próbkowania strumienia w Hz (do osi czasu wykresu).</summary>
    public double SampleRate { get; }

    /// <summary>Liczba ostatnich próbek zapamiętywanych na każdy pas.</summary>
    public int Capacity { get; }

    /// <summary>Licznik wszystkich dopisanych próbek pasa (monotoniczny).</summary>
    public long TotalWritten(int lane)
    {
        lock (_gate)
        {
            return _written[CheckLane(lane)];
        }
    }

    public void Write(int lane, ReadOnlySpan<float> samples)
    {
        CheckLane(lane);
        lock (_gate)
        {
            float[] ring = _rings[lane];
            long position = _written[lane];
            foreach (float sample in samples)
            {
                ring[(int)(position++ % Capacity)] = sample;
            }

            _written[lane] = position;
        }
    }

    /// <summary>Dopisuje próbki PCM 16-bit przeskalowane do zakresu −1…1.</summary>
    public void Write(int lane, ReadOnlySpan<short> samples)
    {
        CheckLane(lane);
        lock (_gate)
        {
            float[] ring = _rings[lane];
            long position = _written[lane];
            foreach (short sample in samples)
            {
                ring[(int)(position++ % Capacity)] = sample / 32768f;
            }

            _written[lane] = position;
        }
    }

    /// <summary>Kopiuje ostatnie próbki pasa (najstarsza pierwsza); zwraca liczbę skopiowanych próbek.</summary>
    public int CopyLast(int lane, Span<float> destination)
    {
        CheckLane(lane);
        lock (_gate)
        {
            int available = (int)Math.Min(_written[lane], Capacity);
            int count = Math.Min(destination.Length, available);
            float[] ring = _rings[lane];
            long start = _written[lane] - count;
            for (int i = 0; i < count; i++)
            {
                destination[i] = ring[(int)((start + i) % Capacity)];
            }

            return count;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            for (int lane = 0; lane < _rings.Length; lane++)
            {
                Array.Clear(_rings[lane]);
            }
        }
    }

    private int CheckLane(int lane)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lane);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(lane, _rings.Length);
        return lane;
    }
}

public enum ScopeTriggerMode
{
    /// <summary>Bez wyzwalania: zawsze ostatnie próbki (obraz „płynie”).</summary>
    Off,

    /// <summary>Zbocze narastające przez poziom wyzwalania.</summary>
    Rising,

    /// <summary>Zbocze opadające przez poziom wyzwalania.</summary>
    Falling,
}

/// <summary>Wyzwalanie wykresu: znajduje początek okna tak, by ten sam punkt przebiegu zawsze zaczynał wykres.</summary>
public static class ScopeTrigger
{
    public static int FindStart(ReadOnlySpan<float> data, int window, ScopeTriggerMode mode, float level = float.NaN, float preTriggerFraction = 0.1f)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(window);
        if (data.Length <= window) return 0;
        int lastStart = data.Length - window;
        if (mode == ScopeTriggerMode.Off) return lastStart;

        float min = float.MaxValue;
        float max = float.MinValue;
        foreach (float sample in data[Math.Max(0, data.Length - (2 * window))..])
        {
            if (sample < min) min = sample;
            if (sample > max) max = sample;
        }

        float range = max - min;
        if (float.IsNaN(level) && range < 1e-6f) return lastStart;

        float threshold = float.IsNaN(level) ? (min + max) / 2f : level;
        float margin = Math.Max(range, 1e-3f) * 0.1f;
        int lookBack = Math.Max(4, window / 8);
        int pre = Math.Clamp((int)(window * preTriggerFraction), 0, window / 2);
        bool rising = mode == ScopeTriggerMode.Rising;

        for (int i = lastStart + pre; i >= Math.Max(1, pre); i--)
        {
            bool crossed = rising
                ? data[i - 1] < threshold && data[i] >= threshold
                : data[i - 1] > threshold && data[i] <= threshold;
            if (!crossed) continue;

            bool armed = false;
            for (int k = i - 1; k >= Math.Max(0, i - lookBack) && !armed; k--)
            {
                armed = rising ? data[k] < threshold - margin : data[k] > threshold + margin;
            }

            if (armed) return Math.Clamp(i - pre, 0, lastStart);
        }

        return lastStart;
    }
}

/// <summary>Decymacja min/max kolumn pikseli — nie gubi wąskich impulsów przy szerokim oknie czasu.</summary>
public static class ScopeDecimator
{
    public static void MinMax(ReadOnlySpan<float> samples, int columns, Span<(float Min, float Max)> destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, columns);
        if (samples.IsEmpty)
        {
            destination[..columns].Clear();
            return;
        }

        for (int column = 0; column < columns; column++)
        {
            int from = (int)((long)column * samples.Length / columns);
            int to = Math.Max(from + 1, (int)((long)(column + 1) * samples.Length / columns));
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = from; i < to && i < samples.Length; i++)
            {
                float value = samples[i];
                if (value < min) min = value;
                if (value > max) max = value;
            }

            destination[column] = (min, max);
        }
    }
}
