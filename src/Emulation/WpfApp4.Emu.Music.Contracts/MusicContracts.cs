namespace WpfApp4.Emu.Music.Contracts;

/// <summary>Układ dźwiękowy, na który napisano utwór.</summary>
public enum MusicChip { Sid, Ay, AdLib, Pokey, Paula }

/// <summary>Metadane utworu (z nagłówka pliku). Pola nieznane w danym formacie są puste, nie null.</summary>
public sealed record MusicInfo(
    string Title,
    string Author,
    string Released,
    string Format,
    MusicChip Chip,
    int Songs,
    int StartSong,
    TimeSpan? Duration,
    string Comment = "",
    string Details = "");

/// <summary>Wyrenderowany blok dźwięku: miks i opcjonalnie osobne głosy (kanały układu).</summary>
public interface IMusicPlayer : IDisposable
{
    MusicInfo Info { get; }

    /// <summary>Częstotliwość próbkowania wyjścia, Hz (44 100).</summary>
    int SampleRate { get; }

    /// <summary>Nazwy głosów do wykresów („Głos 1”, „Kanał A”…). Liczba = długość tablicy głosów w <see cref="Render"/>.</summary>
    IReadOnlyList<string> VoiceNames { get; }

    /// <summary>Numer bieżącego podutworu (od 1).</summary>
    int CurrentSong { get; }

    /// <summary>Wybiera podutwór (1…<see cref="MusicInfo.Songs"/>) i startuje go od początku.</summary>
    void SelectSong(int song);

    /// <summary>Wraca na początek bieżącego podutworu.</summary>
    void Restart();

    /// <summary>Czas odtworzony od początku podutworu (czas emulowany, nie ścienny).</summary>
    TimeSpan Position { get; }

    /// <summary>Utwór się skończył (nie dotyczy zapętlonych).</summary>
    bool Ended { get; }

    /// <summary>
    /// Emuluje i zapisuje dokładnie <paramref name="count"/> próbek miksu mono do <paramref name="master"/>.
    /// Gdy <paramref name="voices"/> nie jest null, zapisuje też te same próbki każdego głosu (voices[i] ma ≥ count próbek; i &lt; <see cref="VoiceNames"/>.Count).
    /// Po końcu utworu wypełnia ciszą.
    /// </summary>
    void Render(short[] master, short[][]? voices, int count);

    /// <summary>Rejestry układu do podglądu w UI (nazwa, wartość).</summary>
    IReadOnlyList<(string Name, byte Value)> ReadRegisters();
}

/// <summary>Opcjonalny kontrakt dla odtwarzaczy obsługujących przełączanie rewizji/modelu układu dźwiękowego w locie (np. SID 6581/8580, AY/YM, OPL2/OPL3).</summary>
public interface IChipRevisionSelectable
{
    IReadOnlyList<string> AvailableChipRevisions { get; }

    string SelectedChipRevision { get; }

    void SelectChipRevision(string revision);
}

/// <summary>Format pliku muzycznego wykrywany przez rejestr na podstawie publicznego konstruktora bezparametrowego.</summary>
public interface IMusicFormat
{
    /// <summary>Nazwa formatu do UI, np. „PSID/RSID”, „YM”.</summary>
    string Name { get; }

    MusicChip Chip { get; }

    /// <summary>Rozszerzenia z kropką, małymi literami: „.sid”.</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Szybkie sprawdzenie nagłówka/rozszerzenia bez pełnego parsowania; nie rzuca wyjątków.</summary>
    bool Probe(ReadOnlySpan<byte> data, string fileName);

    /// <summary>Wczytuje plik i zwraca gotowy odtwarzacz. Rzuca <see cref="MusicFormatException"/> dla uszkodzonych danych.</summary>
    IMusicPlayer Load(byte[] data, string fileName);
}

/// <summary>Plik nie jest poprawny w swoim formacie albo używa nieobsługiwanej funkcji (komunikat po polsku, pokazywany użytkownikowi).</summary>
public sealed class MusicFormatException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Rozszerzenie pliku (z kropką, małymi literami), gdy żaden format nie przyjął pliku; w innych przypadkach null.</summary>
    public string? Extension { get; init; }
}
