namespace WpfApp4.Emu.Abstractions;

/// <summary>Strumień dźwięku PCM 16-bit mono produkowany przez emulowany układ (SID, AY…): host odczytuje gotowe próbki w tempie odtwarzania.</summary>
public interface IAudioStreamSource
{
    /// <summary>Częstotliwość próbkowania strumienia w Hz.</summary>
    int SampleRate { get; }

    /// <summary>Kopiuje gotowe próbki do bufora, brakujące uzupełnia ostatnią wartością; zwraca liczbę prawdziwych próbek. Bezpieczne wołane z wątku audio.</summary>
    int ReadSamples(Span<short> destination);
}

/// <summary>Strumień z buforem próbek, odczytywany przez jednego konsumenta.</summary>
public interface IBufferedAudioStreamSource : IAudioStreamSource
{
    int AvailableSamples { get; }
}

/// <summary>Strumień PCM 16-bit z próbkami przeplatanymi lewy, prawy.</summary>
public interface IStereoAudioStreamSource : IAudioStreamSource
{
    /// <summary>Kopiuje gotowe pary próbek do bufora; zwraca liczbę par.</summary>
    int ReadStereoSamples(Span<short> interleaved);
}

/// <summary>Strumień dźwięku, który bywa nieaktywny (np. magistrala PC bez AdLib/Covox): host pomija źródło, gdy <see cref="HasAudioStream"/> jest false.</summary>
public interface IAudioStreamAvailability : IAudioStreamSource
{
    bool HasAudioStream { get; }
}
