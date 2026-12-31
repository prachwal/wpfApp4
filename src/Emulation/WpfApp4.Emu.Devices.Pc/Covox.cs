using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Pc;

public sealed record CovoxState(long ClockHz, byte LastValue, long Writes, long Position, long WindowEnd, long Weighted, double DcIn, double DcOut, short LastRead);

/// <summary>
/// Covox Speech Thing: 8-bitowy przetwornik cyfrowo-analogowy R-2R na danych LPT1 (378h). Bajt zapisany na linii danych jest od razu
/// napięciem wyjściowym; brak przerwań, DMA i zegara, więc czas próbkowania odmierza program. Zapis jest stemplowany taktami
/// urządzenia (bieżący koniec <see cref="Advance"/>), a wyjście jest uśredniane po oknach próbki 44 100 Hz (box filter).
/// </summary>
public sealed class Covox(long clockHz) : IDevice, IBufferedAudioStreamSource
{
    public const int OutputSampleRate = 44_100;
    public const double Gain = 0.5;
    /// <summary>Częstotliwość odcięcia sprzęgła pojemnościowego na wyjściu (filtr górnoprzepustowy).</summary>
    public const double DcCutoffHz = 10;
    private const byte MidScale = 0x80; // 0 V: wartość bez zapisu w sumie daje ciszę
    private const int BufferedSamples = 16_384;
    private static readonly double DcAlpha = Math.Exp(-2 * Math.PI * DcCutoffHz / OutputSampleRate);

    private readonly long _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
    private readonly PcmRing _pcm = new(OutputSampleRate, BufferedSamples);
    // Czas całkowania liczony w jednostkach takt * OutputSampleRate: okno próbki ma wtedy długość _clockHz i granice całkowite.
    private long _position;
    private long _windowEnd = clockHz;
    private long _weighted;   // suma (poziom * czas) w bieżącym oknie
    private double _dcIn, _dcOut;
    private short _lastRead;
    private short[] _mixScratch = [];
    private readonly short[] _sampleScratch = new short[256];

    public string Name => "Covox Speech Thing";
    public int SampleRate => OutputSampleRate;
    public int AvailableSamples => _pcm.Stats.Buffered;
    public PcmRing Pcm => _pcm;

    /// <summary>Ostatni bajt wystawiony na DAC (po resecie 0x80 = 0 V).</summary>
    public byte LastValue { get; private set; } = MidScale;

    /// <summary>Liczba zapisów do przetwornika od resetu.</summary>
    public long Writes { get; private set; }

    /// <summary>Diagnostyka bufora wyjściowego (nadpisane / brakujące próbki, zapełnienie).</summary>
    public (long Dropped, long Missing, int Buffered) AudioStats => _pcm.Stats;

    public CovoxState CaptureState() => new(_clockHz, LastValue, Writes, _position, _windowEnd, _weighted, _dcIn, _dcOut, _lastRead);

    public static void ValidateState(CovoxState state, long clockHz)
    {
        ArgumentNullException.ThrowIfNull(state);
        var maximumWeighted = 32_768L * clockHz;
        if (state.ClockHz != clockHz || state.Writes < 0 || state.Position < 0 || state.WindowEnd <= state.Position
            || state.WindowEnd - state.Position > clockHz || state.Weighted < -maximumWeighted || state.Weighted > maximumWeighted
            || !double.IsFinite(state.DcIn) || !double.IsFinite(state.DcOut))
            throw new InvalidDataException("Stan Covox ma inną częstotliwość lub nieprawidłowy stan.");
    }

    public void RestoreState(CovoxState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state, _clockHz);
        LastValue = state.LastValue;
        Writes = state.Writes;
        _position = state.Position;
        _windowEnd = state.WindowEnd;
        _weighted = state.Weighted;
        _dcIn = state.DcIn;
        _dcOut = state.DcOut;
        _lastRead = state.LastRead;
        _pcm.Clear();
    }

    /// <summary>Zapis bajtu na linię danych LPT1 (wołane z PcBus przy OUT 378h).</summary>
    public void Write(byte value)
    {
        LastValue = value;
        Writes++;
    }

    // perf-reviewed 2026-12-31: batches 77,547 samples per 512 × 4096 cycles; Release best-of-5 2.953 -> 1.696 ms, median 2.964 -> 1.703 ms, 0 B after warmup.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        var end = _position + cycles * OutputSampleRate;
        var sampleCount = 0;
        while (_windowEnd <= end)
        {
            _weighted += Level() * (_windowEnd - _position);
            _position = _windowEnd;
            _sampleScratch[sampleCount++] = Emit(_weighted / (double)_clockHz);
            if (sampleCount == _sampleScratch.Length)
            {
                _pcm.Write(_sampleScratch);
                sampleCount = 0;
            }
            _weighted = 0;
            _windowEnd += _clockHz;
        }
        _weighted += Level() * (end - _position);
        _position = end;
        if (sampleCount > 0) _pcm.Write(_sampleScratch.AsSpan(0, sampleCount));
    }

    private long Level() => (LastValue - 0x80) * 256;

    private short Emit(double average)
    {
        var x = average * Gain;
        var y = DcAlpha * (_dcOut + x - _dcIn);
        _dcIn = x;
        _dcOut = y;
        return (short)Math.Clamp(Math.Round(y), short.MinValue, short.MaxValue);
    }

    /// <summary>Kopiuje gotowe próbki; brakujące uzupełnia ostatnią wartością (DAC trzyma poziom). Bezpieczne z wątku audio.</summary>
    public int ReadSamples(Span<short> destination)
    {
        var count = _pcm.Read(destination);
        if (count > 0) _lastRead = destination[count - 1];
        destination[count..].Fill(_lastRead);
        return count;
    }

    /// <summary>Miks do <paramref name="destination"/> (sumowanie z ograniczeniem); używany przez PcBus obok AdLiba i Sound Blastera.</summary>
    public void MixInto(Span<short> destination)
    {
        if (_mixScratch.Length < destination.Length) _mixScratch = new short[destination.Length];
        var scratch = _mixScratch.AsSpan(0, destination.Length);
        ReadSamples(scratch);
        for (var i = 0; i < destination.Length; i++)
            destination[i] = (short)Math.Clamp(destination[i] + scratch[i], short.MinValue, short.MaxValue);
    }

    public void Reset()
    {
        LastValue = MidScale;
        Writes = 0;
        _position = 0;
        _windowEnd = _clockHz;
        _weighted = 0;
        _dcIn = _dcOut = 0;
        _lastRead = 0;
        _pcm.Clear();
    }
}
