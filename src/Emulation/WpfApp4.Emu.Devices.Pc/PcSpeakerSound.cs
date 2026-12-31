using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.Devices.Pc;

public sealed record PcSpeakerSoundState(long ClockHz, long SampleNumerator, double Phase,
    long HighNumerator = 0, double PreviousInput = 0, double PreviousOutput = 0);

/// <summary>
/// Głośniczek IBM PC: całkowanie poziomu OUT2 przy włączonym bicie danych portu 61h.
/// Próbki powstają w wątku emulacji, także dla impulsów trybu 0 i bezpośrednich zmian bitu danych.
/// </summary>
// perf-reviewed 2026-12-22: cisza bez historii pomija filtr i zapisuje próbki zbiorczo. Release PcBus.Advance(6) × 10 M:
// 334,8 → 284,4 ms (4,77 MHz), 451,2 → 411,5 ms (8 MHz), 0 B. AtBus × 5 M: 417,2 → 454,9 ms,
// 339,1 → 369,7 ms i 402,3 → 453,0 ms (6/10/10 MHz COM1), 0 B; dodatkowy tor audio działa na AT.
public sealed class PcSpeakerSound(PcSpeaker speaker, long clockHz) : IBufferedAudioStreamSource
{
    public const int OutputSampleRate = 44_100;
    /// <summary>Amplituda pojedynczego stanu głośniczka (połowa skali 16 bit).</summary>
    public const short Amplitude = 6_000;
    private const int BufferedSamples = 16_384;
    private const int InitialScratchSamples = 4_096;
    // Przybliżenie sprzężenia zmiennego głośnika; 120 Hz odpowiada modelowi filtra 86Box.
    private static readonly double DcDecay = Math.Exp(-2 * Math.PI * 120 / OutputSampleRate);

    private readonly PcmRing _pcm = new(OutputSampleRate, BufferedSamples);
    private readonly long _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
    private long _sampleNumerator;
    private long _highNumerator;
    private double _previousInput;
    private double _previousOutput;
    private bool _signalActive;
    private short[] _sampleScratch = new short[InitialScratchSamples];
    private short[] _mixScratch = [];

    public int SampleRate => OutputSampleRate;
    public int AvailableSamples => _pcm.Stats.Buffered;
    public PcmRing Pcm => _pcm;

    public int ReadSamples(Span<short> destination)
    {
        int count = _pcm.Read(destination);
        destination[count..].Clear();
        return count;
    }

    /// <summary>Przesuwa dźwięk przy stałym poziomie PIT. Dla zmian OUT2 użyj <see cref="Pit8253.Advance(long, PcSpeakerSound)"/>.</summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        AdvanceLevel(cycles, speaker.TimerOutput);
    }

    internal bool DataEnabled => speaker.DataEnabled;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AdvanceLevel(long cycles, bool timerOutput)
    {
        if (cycles == 0) return;
        var units = cycles * OutputSampleRate;
        var high = timerOutput && speaker.DataEnabled;
        if (!high && !_signalActive)
        {
            var numerator = _sampleNumerator + units;
            if (numerator < _clockHz) { _sampleNumerator = numerator; return; }
            WriteSilence(numerator);
            return;
        }
        AdvanceSignal(units, high);
    }

    // perf-reviewed 2026-12-31: single-sample silence uses PcmRing.WriteSpsc; 10,000 Advance calls, Release median 0.585 -> 0.128 ms (best 0.571 -> 0.125 ms), 0 B after warmup.
    private void WriteSilence(long numerator)
    {
        var count = numerator / _clockHz;
        _sampleNumerator = numerator - count * _clockHz;
        if (count == 1)
        {
            _pcm.WriteSpsc((short)0);
            return;
        }
        if (_sampleScratch.Length < count) _sampleScratch = new short[Math.Max(count, _sampleScratch.Length * 2)];
        var silence = _sampleScratch.AsSpan(0, (int)count);
        silence.Clear();
        _pcm.Write(silence);
    }

    private void AdvanceSignal(long units, bool high)
    {
        var count = (_sampleNumerator + units) / _clockHz;
        if (_sampleScratch.Length < count) _sampleScratch = new short[Math.Max(count, _sampleScratch.Length * 2)];

        var written = 0;
        while (units > 0)
        {
            var part = Math.Min(units, _clockHz - _sampleNumerator);
            if (high) _highNumerator += part;
            _sampleNumerator += part;
            units -= part;
            if (_sampleNumerator != _clockHz) continue;

            var input = 2.0 * Amplitude * _highNumerator / _clockHz;
            var output = input - _previousInput + DcDecay * _previousOutput;
            if (input == 0 && Math.Abs(output) < 0.5) output = 0;
            _previousInput = input;
            _previousOutput = output;
            _sampleScratch[written++] = (short)Math.Clamp(Math.Round(output), short.MinValue, short.MaxValue);
            _sampleNumerator = _highNumerator = 0;
        }
        _signalActive = _highNumerator != 0 || _previousInput != 0 || _previousOutput != 0;
        if (written > 0) _pcm.Write(_sampleScratch.AsSpan(0, written));
    }

    /// <summary>Dodaje próbki głośniczka do <paramref name="destination"/> (sumowanie z ograniczeniem); brak próbek to cisza.</summary>
    public int MixInto(Span<short> destination)
    {
        if (_mixScratch.Length < destination.Length) _mixScratch = new short[destination.Length];
        var scratch = _mixScratch.AsSpan(0, destination.Length);
        var count = _pcm.Read(scratch);
        scratch[count..].Clear();
        for (var i = 0; i < destination.Length; i++)
            destination[i] = (short)Math.Clamp(destination[i] + scratch[i], short.MinValue, short.MaxValue);
        return count;
    }

    public void Reset()
    {
        _pcm.Clear();
        _sampleNumerator = 0;
        _highNumerator = 0;
        _previousInput = _previousOutput = 0;
        _signalActive = false;
    }

    // Phase pozostaje w formacie dla starszych migawek syntetycznego generatora tonu.
    public PcSpeakerSoundState CaptureState() => new(_clockHz, _sampleNumerator, 0, _highNumerator, _previousInput, _previousOutput);

    public static void ValidateState(PcSpeakerSoundState state, long clockHz)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ClockHz != clockHz || state.SampleNumerator < 0 || state.SampleNumerator >= clockHz
            || !double.IsFinite(state.Phase) || state.Phase is < 0 or >= 1
            || state.HighNumerator < 0 || state.HighNumerator > state.SampleNumerator
            || !double.IsFinite(state.PreviousInput) || state.PreviousInput is < 0 or > 2 * Amplitude
            || !double.IsFinite(state.PreviousOutput) || Math.Abs(state.PreviousOutput) > 4 * Amplitude)
            throw new InvalidDataException("Invalid PC speaker state.");
    }

    public void RestoreState(PcSpeakerSoundState state)
    {
        ValidateState(state, _clockHz);
        _pcm.Clear();
        _sampleNumerator = state.SampleNumerator;
        _highNumerator = state.HighNumerator;
        _previousInput = state.PreviousInput;
        _previousOutput = state.PreviousOutput;
        _signalActive = _highNumerator != 0 || _previousInput != 0 || _previousOutput != 0;
    }
}
