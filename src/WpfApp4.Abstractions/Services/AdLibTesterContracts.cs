namespace WpfApp4.Services;

/// <summary>Operator FM: modulator (pierwszy) albo nośna (carrier).</summary>
public enum AdLibOperatorRole { Modulator, Carrier }

/// <summary>Parametr operatora z rejestrów 20h/40h/60h/80h/E0h. Wartości logiczne: 0 albo 1.</summary>
public enum AdLibOperatorParameter { Multiplier, Ksl, TotalLevel, Attack, Decay, SustainLevel, Release, Waveform, Tremolo, Vibrato, Sustained, Ksr }

public sealed record AdLibOperatorSnapshot(
    int Multiplier,
    int Ksl,
    int TotalLevel,
    int Attack,
    int Decay,
    int SustainLevel,
    int Release,
    int Waveform,
    bool Tremolo,
    bool Vibrato,
    bool Sustained,
    bool Ksr);

/// <summary>Głos YM3812 (0–8). <see cref="Note"/> = null, gdy głos jest wolny.</summary>
public sealed record AdLibVoiceSnapshot(int Voice, int? Note, string? NoteName);

/// <summary>Stan testera AdLib widoczny dla MCP. Presety i głosy są w stanie, nie w opisie narzędzia.</summary>
public sealed record AdLibTesterState(
    IReadOnlyList<string> Presets,
    string SelectedPreset,
    AdLibOperatorSnapshot Modulator,
    AdLibOperatorSnapshot Carrier,
    int Feedback,
    bool Additive,
    int Octave,
    int BaseNote,
    double Volume,
    IReadOnlyList<AdLibVoiceSnapshot> Voices,
    string? AudioError);

/// <summary>Sterowanie testerem AdLib z zewnątrz (serwer MCP). Implementuje ViewModel modułu Music.</summary>
public interface IAdLibTesterController
{
    AdLibTesterState GetState();

    /// <summary>Wczytuje preset po nazwie (bez względu na wielkość liter). Zwraca false, gdy nie ma takiego presetu.</summary>
    bool SelectPreset(string name);

    /// <summary>Ustawia parametr operatora. Wartość spoza zakresu parametru rzuca <see cref="ArgumentOutOfRangeException"/>.</summary>
    void SetOperatorParameter(AdLibOperatorRole role, AdLibOperatorParameter parameter, int value);

    void SetFeedback(int value);

    void SetAdditive(bool enabled);

    void SetOctave(int octave);

    /// <summary>Głośność wyjścia 0–2 (1 = bez zmian).</summary>
    void SetVolume(double volume);

    /// <summary>Nuta MIDI (0–127). Uruchamia wyjście audio, jeśli nie działa.</summary>
    void NoteOn(int midiNote);

    void NoteOff(int midiNote);

    void AllNotesOff();
}
