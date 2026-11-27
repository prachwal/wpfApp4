namespace WpfApp4.Emu.Abstractions;

/// <summary>Stan głośniczka: czy gra i z jaką częstotliwością.</summary>
public readonly record struct SpeakerState(bool Enabled, double FrequencyHz);

/// <summary>Źródło stanu głośniczka dla hosta (odtwarzacz dźwięku); odczyt z dowolnego wątku.</summary>
public interface ISpeakerSource
{
    SpeakerState State { get; }
}

/// <summary>Źródło kodów POST dla hosta (kafelek w GUI); odczyt z dowolnego wątku.</summary>
public interface IPostCodeSource
{
    /// <summary>Ostatni kod zapisany na port 80h; null, gdy BIOS jeszcze nic nie wysłał.</summary>
    byte? LastCode { get; }

    /// <summary>Ile razy zapisano port od startu maszyny.</summary>
    long WriteCount { get; }

    /// <summary>Kilka ostatnich kodów (najstarszy pierwszy).</summary>
    IReadOnlyList<byte> Recent { get; }
}
