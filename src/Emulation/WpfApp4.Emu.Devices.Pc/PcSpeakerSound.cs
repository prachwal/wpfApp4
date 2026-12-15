using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Pc;

public sealed record PcSpeakerSoundState(long ClockHz, long SampleNumerator, double Phase);

/// <summary>
/// Dźwięk głośniczka IBM PC dla hosta: fala prostokątna o częstotliwości z kanału 2 PIT (stan z <see cref="PcSpeaker.State"/>),
/// próbkowana w taktach emulacji na 44 100 Hz. Cisza, gdy głośniczek jest wyłączony (bramka timera albo bit danych portu B).
/// Próbki liczone są w wątku emulacji, więc wątek audio nie czyta stanu maszyny.
/// </summary>
// perf-reviewed 2026-12-02: Advance zbiorczo (stan głośniczka raz na porcję, zapis do PcmRing jednym wywołaniem, bufor rośnie tylko raz); w Release 10 M taktów: sam głośniczek ok. 1,2 ms ponad bazę (patrz PcBus).
public sealed class PcSpeakerSound(PcSpeaker speaker, long clockHz)
{
    public const int OutputSampleRate = 44_100;
    /// <summary>Amplituda pojedynczego stanu głośniczka (połowa skali 16 bit).</summary>
    public const short Amplitude = 6_000;
    private const int BufferedSamples = 16_384;
    private const int InitialScratchSamples = 4_096;

    private readonly PcmRing _pcm = new(OutputSampleRate, BufferedSamples);
    private readonly long _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
    private long _sampleNumerator;
    private double _phase;
    private short[] _sampleScratch = new short[InitialScratchSamples];
    private short[] _mixScratch = [];

    /// <summary>
    /// Próbki za odcinek taktów: stan głośniczka czytany raz na porcję (zmienia się tylko między krokami magistrali), a zapis do
    /// <see cref="PcmRing"/> zbiorczy, bez blokady na każdą próbkę. Odcinek bez próbki nie czyta stanu wcale.
    /// </summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        _sampleNumerator += cycles * OutputSampleRate;
        var count = _sampleNumerator / _clockHz;
        if (count == 0) return;
        _sampleNumerator -= count * _clockHz;
        // Wzrost geometryczny: przy zmiennych odcinkach nie powstaje alokacja na każdy nowy rozmiar.
        if (_sampleScratch.Length < count) _sampleScratch = new short[Math.Max(count, _sampleScratch.Length * 2)];
        var samples = _sampleScratch.AsSpan(0, (int)count);
        Fill(samples, speaker.State);
        _pcm.Write(samples);
    }

    private void Fill(Span<short> samples, SpeakerState state)
    {
        if (!state.Enabled)
        {
            samples.Clear();
            _phase = 0;
            return;
        }

        // Krok fazy < 0,5 (częstotliwość ≤ 20 kHz przy 44,1 kHz), więc jedno odjęcie 1 utrzymuje fazę w [0, 1).
        var step = state.FrequencyHz / OutputSampleRate;
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = _phase < 0.5 ? Amplitude : (short)-Amplitude;
            _phase += step;
            if (_phase >= 1) _phase -= 1;
        }
    }

    /// <summary>Dodaje próbki głośniczka do <paramref name="destination"/> (sumowanie z ograniczeniem); brak próbek to cisza.</summary>
    public void MixInto(Span<short> destination)
    {
        if (_mixScratch.Length < destination.Length) _mixScratch = new short[destination.Length];
        var scratch = _mixScratch.AsSpan(0, destination.Length);
        var count = _pcm.Read(scratch);
        scratch[count..].Clear();
        for (var i = 0; i < destination.Length; i++)
            destination[i] = (short)Math.Clamp(destination[i] + scratch[i], short.MinValue, short.MaxValue);
    }

    public void Reset()
    {
        _pcm.Clear();
        _sampleNumerator = 0;
        _phase = 0;
    }

    public PcSpeakerSoundState CaptureState() => new(_clockHz, _sampleNumerator, _phase);

    public static void ValidateState(PcSpeakerSoundState state, long clockHz)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ClockHz != clockHz || state.SampleNumerator < 0 || state.SampleNumerator >= clockHz
            || !double.IsFinite(state.Phase) || state.Phase is < 0 or >= 1)
            throw new InvalidDataException("Invalid PC speaker state.");
    }

    public void RestoreState(PcSpeakerSoundState state)
    {
        ValidateState(state, _clockHz);
        _pcm.Clear();
        _sampleNumerator = state.SampleNumerator;
        _phase = state.Phase;
    }
}
