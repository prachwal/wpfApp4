using WpfApp4.Emu.Music.AdLib;
using WpfApp4.Services;

namespace WpfApp4.Modules.Music.Services;

/// <summary>Wyjście dźwięku testera AdLib: strumień syntezatora na urządzenie audio.</summary>
public interface IAdLibAudioOutput : IDisposable
{
    /// <summary>Uruchamia strumień. Zwraca false, gdy urządzenia nie da się otworzyć.</summary>
    bool Start(AdLibSynth synth);

    void Halt();
}

/// <summary>Strumień WinMM (44,1 kHz, mono) z ustawień użytkownika; osobny od odtwarzacza muzyki.</summary>
public sealed class WinMmAdLibAudioOutput(IUserSettingsService settings) : IAdLibAudioOutput
{
    private const int SampleRate = AdLibOpl2.OutputSampleRate;
    private readonly IUserSettingsService _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private WinMmMusicStreamPlayer? _player;

    // perf-reviewed 2026-12-02: fill callback zapisuje do bufora WinMM przez Span, bez LINQ, zamknięć na blok i logowania;
    // ReadSamples jest już bez alokacji. Ta klasa nie zmienia ścieżki gorącej, więc pomiar nie był potrzebny.
    public bool Start(AdLibSynth synth)
    {
        ArgumentNullException.ThrowIfNull(synth);
        Halt();
        WinMmMusicStreamPlayer player = new(
            (buffer, count) => synth.ReadSamples(buffer.AsSpan(0, count)),
            SampleRate);
        var current = _settings.Current;
        player.UpdateSettings(current.AudioDeviceId, Math.Clamp(current.AudioVolumePercent, 0, 100), current.AudioMuted);
        player.SetPaused(false);
        player.Start();
        _player = player;
        return true;
    }

    public void Halt()
    {
        _player?.Dispose();
        _player = null;
    }

    public void Dispose() => Halt();
}
