namespace WpfApp4.Services;

/// <summary>
/// Monitor phosphor / monochrome display filter mode shared across all emulated machines.
/// </summary>
public enum MonitorPhosphorMode
{
    Color = 0,
    Green = 1,
    Amber = 2,
    Monochrome = 3
}

/// <summary>
/// Machine-agnostic contract for capturing PNG screenshots and recording 16-bit mono PCM WAV audio.
/// </summary>
public interface IEmulatorCaptureController
{
    bool IsRecordingWav { get; }

    bool SaveScreenshotToFile(string filePath);

    bool StartWavRecording(string filePath);

    string? StopWavRecording();
}

/// <summary>
/// Machine-agnostic display post-processing options (CRT scanlines and phosphor filter).
/// </summary>
public interface IEmulatorDisplayOptions
{
    bool ShowScanlines { get; set; }

    MonitorPhosphorMode PhosphorMode { get; set; }
}

/// <summary>
/// Machine-agnostic model / ROM profile selection and persistence contract.
/// </summary>
public interface IEmulatorProfileSelector
{
    string SelectedProfileId { get; }

    IReadOnlyList<string> AvailableProfileIds { get; }

    bool SelectProfile(string profileId);
}
