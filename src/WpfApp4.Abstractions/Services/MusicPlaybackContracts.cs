namespace WpfApp4.Services;

/// <summary>Akcje transportu odtwarzacza muzyki (przyciski i narzędzie MCP music_control).</summary>
public enum MusicTransportAction { Play, Pause, Stop, Restart, PreviousSubtune, NextSubtune }

/// <summary>Stan odtwarzacza muzyki widoczny dla MCP. Czas i tytuł są takie jak w UI.</summary>
public sealed record MusicPlaybackState(
    bool HasTrack,
    bool IsPlaying,
    bool IsLooping,
    string Title,
    int CurrentSubtune,
    int SubtuneCount,
    string Position,
    string? Status,
    IReadOnlyList<string> SupportedExtensions);

/// <summary>Sterowanie odtwarzaczem muzyki z zewnątrz (serwer MCP). Implementuje ViewModel modułu Music.</summary>
public interface IMusicPlaybackController
{
    MusicPlaybackState GetState();

    /// <summary>Wczytuje plik i startuje go. Zwraca false, gdy plik nie jest obsługiwany (powód w <see cref="MusicPlaybackState.Status"/>).</summary>
    bool LoadFile(string path);

    void Transport(MusicTransportAction action);

    /// <summary>Zapętlenie: po końcu utworu wraca na początek zamiast się zatrzymać.</summary>
    void SetLooping(bool enabled);
}
