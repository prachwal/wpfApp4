namespace WpfApp4.Emu.ChipDemos.Analysis;

public static class AudioAnalysis
{
    public static double ZeroCrossingFrequency(ReadOnlySpan<short> samples, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        var crossingCount = 0;
        var first = 0d;
        var last = 0d;
        for (var i = 1; i < samples.Length; i++)
        {
            if (samples[i - 1] > 0 || samples[i] <= 0) continue;
            var crossing = i - 1d + (double)-samples[i - 1] / (samples[i] - samples[i - 1]);
            if (crossingCount++ == 0) first = crossing;
            last = crossing;
        }
        return crossingCount < 2 || last <= first ? 0 : (crossingCount - 1) * sampleRate / (last - first);
    }
    public static double Rms(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0) return 0;
        var sum = 0d;
        foreach (var sample in samples) sum += (double)sample * sample;
        return Math.Sqrt(sum / samples.Length) / 32767;
    }

    public static double Peak(ReadOnlySpan<short> samples)
    {
        var peak = 0;
        foreach (var sample in samples) peak = Math.Max(peak, Math.Abs((int)sample));
        return peak / 32767d;
    }

    public static double DutyCycle(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0) return 0;
        var high = 0;
        foreach (var sample in samples) if (sample > 0) high++;
        return high / (double)samples.Length;
    }

    public static double Goertzel(ReadOnlySpan<short> samples, int sampleRate, double frequencyHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequencyHz);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frequencyHz, sampleRate / 2d, nameof(frequencyHz));
        if (samples.IsEmpty) return 0;
        var coefficient = 2 * Math.Cos(Math.Tau * frequencyHz / sampleRate);
        var previous = 0d;
        var previous2 = 0d;
        foreach (var sample in samples) { var current = sample / 32767d + coefficient * previous - previous2; previous2 = previous; previous = current; }
        var power = Math.Max(0, previous * previous + previous2 * previous2 - coefficient * previous * previous2);
        return Math.Clamp(2 * Math.Sqrt(power) / samples.Length, 0, 1);
    }

    public static double DominantFrequency(ReadOnlySpan<short> samples, int sampleRate, IReadOnlyList<double> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var dominant = 0d;
        var maximum = double.NegativeInfinity;
        foreach (var frequency in candidates)
        {
            var amplitude = Goertzel(samples, sampleRate, frequency);
            if (amplitude > maximum) { maximum = amplitude; dominant = frequency; }
        }
        return dominant;
    }

    public static double Db(double a, double b)
    {
        if (a < 0 || b < 0 || !double.IsFinite(a) || !double.IsFinite(b)) throw new ArgumentOutOfRangeException(nameof(a));
        if (a == 0 && b == 0) return 0;
        if (a == 0) return double.NegativeInfinity;
        if (b == 0) return double.PositiveInfinity;
        return 20 * Math.Log10(a / b);
    }
}
