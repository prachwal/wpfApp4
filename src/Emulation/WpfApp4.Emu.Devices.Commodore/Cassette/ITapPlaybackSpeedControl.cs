namespace WpfApp4.Emu.Devices.Cassette;

/// <summary>Playback-only speed control for TAP-backed Commodore cassette decks.</summary>
public interface ITapPlaybackSpeedControl
{
    bool IsTapLoaded { get; }
    bool CanChangePlaybackSpeed { get; }
    int PlaybackSpeedMultiplier { get; set; }
}
