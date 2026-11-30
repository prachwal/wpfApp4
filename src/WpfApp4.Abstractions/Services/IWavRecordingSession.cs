namespace WpfApp4.Services;

/// <summary>The sound recorder of a machine session, as <see cref="ViewModels.MachineViewModelBase"/> drives it.</summary>
public interface IWavRecordingSession
{
    bool IsRecordingWav { get; }

    void StartWavRecording(string filePath);

    string? StopWavRecording();
}
